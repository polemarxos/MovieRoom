Option Strict On
Imports System.Collections.Generic
Imports System.Linq
Imports System.Net
Imports System.Net.Http
Imports System.Net.NetworkInformation
Imports System.Net.Sockets
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    Public Enum RoomSource
        Lan = 0          ' on this local network
        Recent = 1       ' joined before, still open
        PublicList = 2   ' the host chose to list it for everyone
    End Enum

    ''' <summary>A room shown in the Join window's list.</summary>
    Public Class RoomInfo
        Public Code As String = ""
        Public Name As String = ""
        Public HostName As String = ""
        Public Title As String = ""
        Public Mode As RoomMode
        Public Locked As Boolean
        Public People As Integer
        Public Candidates As New List(Of String)
        Public Source As RoomSource
        Public Seen As DateTime = DateTime.UtcNow
        Public Closed As Boolean

        Public Function ToJson() As JsonObject
            Dim o As New JsonObject()
            o("mr") = 1 : o("code") = Code : o("name") = Name : o("host") = HostName : o("title") = Title
            o("mode") = If(Mode = RoomMode.Sync, "sync", "stream") : o("lock") = Locked : o("n") = People
            o("ts") = Signaling.NowSeconds()
            If Closed Then o("closed") = True
            Dim a As New JsonArray()
            For Each c As String In Candidates
                a.Add(c)
            Next
            o("c") = a
            Return o
        End Function

        ''' <summary>Nothing when it isn't a valid MovieRoom announcement.</summary>
        Public Shared Function FromJson(o As JsonObject, source As RoomSource) As RoomInfo
            If o Is Nothing OrElse Json.Int(o, "mr") <> 1 Then Return Nothing
            Dim code As String = RoomCode.Normalize(Json.Str(o, "code"))
            If Not RoomCode.IsValid(code) Then Return Nothing
            Dim r As New RoomInfo With {
                .Code = code, .Name = Clip(Json.Str(o, "name"), 40), .HostName = Clip(Json.Str(o, "host"), 24), .Title = Clip(Json.Str(o, "title"), 120),
                .Mode = If(Json.Str(o, "mode") = "sync", RoomMode.Sync, RoomMode.Stream), .Locked = Json.Bool(o, "lock"),
                .People = CInt(Math.Max(0, Math.Min(99, Json.Int(o, "n")))), .Source = source, .Closed = Json.Bool(o, "closed")}
            Dim ts As Long = Json.Int(o, "ts")
            If ts > 0 Then r.Seen = DateTimeOffset.FromUnixTimeSeconds(Math.Min(ts, Signaling.NowSeconds())).UtcDateTime
            Dim arr As JsonArray = TryCast(o("c"), JsonArray)
            If arr IsNot Nothing Then
                For Each n As JsonNode In arr.Take(8)
                    Dim ep As IPEndPoint = Nothing
                    If n IsNot Nothing AndAlso n.GetValueKind() = System.Text.Json.JsonValueKind.String AndAlso NetUtil.TryParseEndpoint(n.GetValue(Of String)(), ep) Then r.Candidates.Add(n.GetValue(Of String)())
                Next
            End If
            Return r
        End Function

        Private Shared Function Clip(s As String, n As Integer) As String
            Dim t As String = If(s, "").Replace(vbCr, " ").Replace(vbLf, " ").Trim()
            Return If(t.Length > n, t.Substring(0, n), t)
        End Function

        ''' <summary>What the Join window passes on: an invite (with addresses) for rooms on this network, the code otherwise.</summary>
        Public Function JoinText() As String
            If Candidates.Count > 0 Then Return RoomCode.MakeInvite(Code, Candidates)
            Return Code
        End Function
    End Class

    ''' <summary>Finding rooms: on the local network (UDP broadcast) and in the public list (a shared ntfy topic).</summary>
    Public Module RoomDirectory

        Public Const LanPort As Integer = 47799
        Public Const PublicTopic As String = "movieroom-public-rooms-v1"
        ''' <summary>Rooms not announced again within this time are gone.</summary>
        Public Const PublicTtlSeconds As Integer = 150

        Private ReadOnly Http As New HttpClient() With {.Timeout = TimeSpan.FromSeconds(15)}

        ''' <summary>Broadcast addresses of this PC's networks (e.g. 192.168.1.255) plus 255.255.255.255.</summary>
        Public Function BroadcastAddresses() As List(Of IPAddress)
            Dim list As New List(Of IPAddress) From {IPAddress.Broadcast}
            Try
                For Each nic As NetworkInterface In NetworkInterface.GetAllNetworkInterfaces()
                    If nic.OperationalStatus <> OperationalStatus.Up OrElse nic.NetworkInterfaceType = NetworkInterfaceType.Loopback Then Continue For
                    For Each ua As UnicastIPAddressInformation In nic.GetIPProperties().UnicastAddresses
                        If ua.Address.AddressFamily <> AddressFamily.InterNetwork OrElse ua.IPv4Mask Is Nothing Then Continue For
                        Dim ip As Byte() = ua.Address.GetAddressBytes(), mask As Byte() = ua.IPv4Mask.GetAddressBytes()
                        If mask.All(Function(b) b = 0) Then Continue For
                        Dim bc(3) As Byte
                        For i As Integer = 0 To 3
                            bc(i) = CByte(ip(i) Or (Not mask(i) And &HFF))
                        Next
                        Dim a As New IPAddress(bc)
                        If Not list.Contains(a) Then list.Add(a)
                    Next
                Next
            Catch
            End Try
            Return list
        End Function

        ''' <summary>One announcement on the local network.</summary>
        Public Async Function AnnounceLanAsync(udp As UdpClient, info As RoomInfo) As Task
            Dim data As Byte() = Encoding.UTF8.GetBytes(info.ToJson().ToJsonString())
            For Each a As IPAddress In BroadcastAddresses()
                Try
                    Await udp.SendAsync(data, New IPEndPoint(a, LanPort))
                Catch
                End Try
            Next
        End Function

        Public Async Function PublishPublicAsync(server As String, info As RoomInfo, ct As CancellationToken) As Task
            Dim o As JsonObject = info.ToJson()
            o.Remove("c")             ' no addresses in the public list: guests find them with the code
            Using req As New HttpRequestMessage(HttpMethod.Post, ServerBase(server) & "/" & PublicTopic)
                req.Content = New StringContent(o.ToJsonString(), Encoding.UTF8, "text/plain")
                Using resp As HttpResponseMessage = Await Http.SendAsync(req, ct)
                    resp.EnsureSuccessStatusCode()
                End Using
            End Using
        End Function

        Private Function ServerBase(server As String) As String
            Return If(String.IsNullOrWhiteSpace(server), "https://ntfy.sh", server.Trim().TrimEnd("/"c))
        End Function

        ''' <summary>Rooms listed publicly in the last couple of minutes (the newest announcement of each; closed ones left out).</summary>
        Public Async Function FetchPublicAsync(server As String, ct As CancellationToken) As Task(Of List(Of RoomInfo))
            Dim text As String = Await Http.GetStringAsync(ServerBase(server) & "/" & PublicTopic & "/json?poll=1&since=" & PublicTtlSeconds & "s", ct)
            Return ParsePublic(text)
        End Function

        ''' <summary>Public for the tests.</summary>
        Public Function ParsePublic(ntfyLines As String) As List(Of RoomInfo)
            Dim latest As New Dictionary(Of String, RoomInfo)
            For Each line As String In ntfyLines.Split(ChrW(10))
                If line.Trim() = "" Then Continue For
                Try
                    Dim ev As JsonObject = TryCast(JsonNode.Parse(line), JsonObject)
                    If ev Is Nothing OrElse Json.Str(ev, "event") <> "message" Then Continue For
                    Dim r As RoomInfo = RoomInfo.FromJson(TryCast(JsonNode.Parse(Json.Str(ev, "message")), JsonObject), RoomSource.PublicList)
                    If r Is Nothing Then Continue For
                    r.Candidates.Clear()
                    Dim old As RoomInfo = Nothing
                    If Not latest.TryGetValue(r.Code, old) OrElse r.Seen >= old.Seen Then latest(r.Code) = r
                Catch
                End Try
            Next
            Return latest.Values.Where(Function(r) Not r.Closed AndAlso (DateTime.UtcNow - r.Seen).TotalSeconds <= PublicTtlSeconds).
                                 OrderByDescending(Function(r) r.People).ThenBy(Function(r) r.Name).ToList()
        End Function

        ''' <summary>Is this code's room still open? (its host publishes an offer every few minutes)</summary>
        Public Async Function CheckRecentAsync(server As String, code As String, ct As CancellationToken) As Task(Of RoomInfo)
            Using sig As New Signaling(server, code)
                Dim offers = (Await sig.PollAsync(600, ct)).Where(Function(m) Json.Str(m, "k") = "offer").ToList()
                If offers.Count = 0 Then Return Nothing
                Dim last As JsonObject = offers.OrderBy(Function(m) Json.Int(m, "ts")).Last()
                If Json.Bool(last, "closed") Then Return Nothing
                Return New RoomInfo With {.Code = RoomCode.Normalize(code), .Source = RoomSource.Recent,
                                          .Name = Json.Str(last, "name"), .HostName = Json.Str(last, "host"), .Title = Json.Str(last, "title"),
                                          .Locked = Json.Bool(last, "lock"), .People = CInt(Json.Int(last, "n")),
                                          .Mode = If(Json.Str(last, "mode") = "sync", RoomMode.Sync, RoomMode.Stream)}
            End Using
        End Function
    End Module

    ''' <summary>Listens for rooms announced on the local network while the Join window is open.</summary>
    Public Class LanBrowser
        Implements IDisposable

        Private _udp As UdpClient
        Private ReadOnly _cts As New CancellationTokenSource()
        Public Event RoomSeen(info As RoomInfo)

        ''' <summary>False when the port can't be opened (another program uses it).</summary>
        Public Function Start(Optional port As Integer = RoomDirectory.LanPort) As Boolean
            Try
                _udp = New UdpClient(AddressFamily.InterNetwork)
                _udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
                _udp.Client.Bind(New IPEndPoint(IPAddress.Any, port))
            Catch ex As Exception
                Log.Write("Local room search unavailable", ex)
                Return False
            End Try
            Dim ct As CancellationToken = _cts.Token
            Task.Run(Async Function()
                         While Not ct.IsCancellationRequested
                             Try
                                 Dim r As UdpReceiveResult = Await _udp.ReceiveAsync(ct)
                                 If r.Buffer.Length > 4096 Then Continue While
                                 Dim info As RoomInfo = RoomInfo.FromJson(TryCast(JsonNode.Parse(Encoding.UTF8.GetString(r.Buffer)), JsonObject), RoomSource.Lan)
                                 If info Is Nothing Then Continue While
                                 info.Seen = DateTime.UtcNow
                                 ' the sender's address is the surest way back to it
                                 Dim roomPort As Integer = 0
                                 For Each c As String In info.Candidates
                                     Dim ep As IPEndPoint = Nothing
                                     If NetUtil.TryParseEndpoint(c, ep) Then roomPort = ep.Port : Exit For
                                 Next
                                 If roomPort > 0 Then info.Candidates.Insert(0, NetUtil.FormatEndpoint(New IPEndPoint(r.RemoteEndPoint.Address, roomPort)))
                                 info.Candidates = info.Candidates.Distinct().ToList()
                                 RaiseEvent RoomSeen(info)
                             Catch ex As OperationCanceledException
                                 Exit While
                             Catch ex As ObjectDisposedException
                                 Exit While
                             Catch
                             End Try
                         End While
                     End Function)
            Return True
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            _cts.Cancel()
            _udp?.Dispose()
        End Sub
    End Class

End Namespace

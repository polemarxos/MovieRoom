Option Strict On
Imports System.Buffers.Binary
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    Public Class JoinOptions
        Public CodeOrInvite As String = ""
        Public Password As String = ""
        Public SignalServer As String = "https://ntfy.sh"
        ''' <summary>Tests: only the UDP path through the routers.</summary>
        Public TestUdpOnly As Boolean
    End Class

    ''' <summary>Joining fails with this; Message is shown to the user as it is.</summary>
    Public Class JoinException
        Inherits Exception
        Public Sub New(message As String, Optional inner As Exception = Nothing)
            MyBase.New(message, inner)
        End Sub
    End Class

    ''' <summary>A guest's side of a room: one connection to the host, the room's clock, and the movie stream.</summary>
    Public Class GuestRoom
        Inherits Room

        Private _peer As PeerConnection
        Private ReadOnly _clock As New ClockSync()
        Private ReadOnly _cts As New CancellationTokenSource()
        Private _proxy As StreamProxy
        Private _closed As Integer
        Private _welcome As TaskCompletionSource(Of Boolean)

        Public ReadOnly Property ConnectedVia As String = ""

        Public Overrides Function HostNowMs() As Long
            Return LocalMs() + _clock.OffsetMs
        End Function

        Public Overrides ReadOnly Property ClockReady As Boolean
            Get
                Return _clock.HasSamples
            End Get
        End Property

        Public ReadOnly Property PingMs As Long
            Get
                Return _clock.RttMs
            End Get
        End Property

        ''' <summary>Stream mode: the address the player opens for a playlist item.</summary>
        Public Function StreamUrl(item As PlaylistItem) As String
            If _proxy Is Nothing Then Return Nothing
            Return _proxy.UrlFor(item)
        End Function

        ' ---------- joining ----------

        Public Shared Async Function JoinAsync(name As String, opt As JoinOptions, progress As Action(Of String), ct As CancellationToken) As Task(Of GuestRoom)
            Dim code As String = Nothing
            Dim inviteCandidates As List(Of String) = Nothing
            If Not RoomCode.ParseJoinText(opt.CodeOrInvite, code, inviteCandidates) Then
                Throw New JoinException("That doesn't look like a room code. It has 8 letters and numbers, like K7PQ-2XMD.")
            End If
            Dim key As Byte() = RoomCode.RoomKey(code, opt.Password)
            Dim room As New GuestRoom() With {.Code = code, .MyName = CleanName(name)}

            Dim hostCandidates As New List(Of IPEndPoint)
            For Each c As String In inviteCandidates
                Dim ep As IPEndPoint = Nothing
                If NetUtil.TryParseEndpoint(c, ep) Then hostCandidates.Add(ep)
            Next

            Dim link As Stream = Nothing
            Dim via As String = ""
            If hostCandidates.Count > 0 Then
                progress?.Invoke("Connecting to the host...")
                Dim sock As Socket = Await NetUtil.ConnectFirstAsync(hostCandidates, 4000, ct)
                If sock IsNot Nothing Then link = New NetworkStream(sock, ownsSocket:=True) : via = sock.RemoteEndPoint.ToString()
            End If

            Dim signal As Signaling = Nothing
            Dim result As RouterResult = Nothing
            Try
                If link Is Nothing Then
                    progress?.Invoke("Looking for the room...")
                    signal = New Signaling(opt.SignalServer, code)
                    Dim offer As JsonObject = Nothing
                    Try
                        offer = (Await signal.PollAsync(1800, ct)).Where(Function(m) Json.Str(m, "k") = "offer").OrderBy(Function(m) Json.Int(m, "ts")).LastOrDefault()
                    Catch ex As OperationCanceledException When ct.IsCancellationRequested
                        Throw
                    Catch ex As Exception
                        Log.Write("Signalling poll failed", ex)
                        If hostCandidates.Count = 0 Then Throw New JoinException("Can't reach the signalling service (" & ex.Message & "). Ask the host for the invite link instead of the code.", ex)
                    End Try
                    If offer IsNot Nothing AndAlso Json.Bool(offer, "closed") Then
                        Throw New JoinException("This room was closed by its host.")
                    End If
                    If offer Is Nothing AndAlso hostCandidates.Count = 0 Then
                        Throw New JoinException("No open room with this code was found. Check the code, and that the host's room is still open.")
                    End If
                    If offer IsNot Nothing Then
                        For Each ep As IPEndPoint In EndpointsOf(offer("c"))
                            If Not hostCandidates.Contains(ep) Then hostCandidates.Add(ep)
                        Next
                        progress?.Invoke("Connecting to the host...")
                        Dim sock As Socket = Await NetUtil.ConnectFirstAsync(hostCandidates, 4000, ct)
                        If sock IsNot Nothing Then link = New NetworkStream(sock, ownsSocket:=True) : via = sock.RemoteEndPoint.ToString()
                    End If

                    If link Is Nothing Then
                        result = Await ThroughRoutersAsync(signal, hostCandidates, progress, ct, opt.TestUdpOnly)
                        link = result.Link
                        via = result.Via
                        room._upnp = result.Upnp
                    End If
                End If
            Finally
                If signal IsNot Nothing Then signal.Dispose()
            End Try

            If link Is Nothing Then
                Dim why As String
                If result IsNot Nothing AndAlso Not result.HostAnswered Then
                    why = "The host's app didn't answer. Check that the host still has the room open, then try again."
                Else
                    why = "The host was found, but both routers blocked every direct path (normal connection, the router port, and the paths through both routers over TCP and UDP)." &
                          Environment.NewLine & Environment.NewLine &
                          "What usually helps: turn on UPnP in either router, or let the other person host. " &
                          "Mobile internet and some providers (CGNAT) are the strictest."
                End If
                Throw New JoinException("Couldn't connect to the host. " & why)
            End If

            room._ConnectedVia = via
            Log.Write("Connected to the host via " & via)
            progress?.Invoke("Checking the room password...")
            Try
                Using t As New CancellationTokenSource(15000)
                    Using linked = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Token)
                        room._peer = Await SecureChannel.HandshakeAsync(link, PeerRole.Guest, key, linked.Token)
                    End Using
                End Using
            Catch ex As System.Security.Authentication.AuthenticationException
                link.Dispose()
                room.ReleaseRouter()
                Throw New JoinException("Wrong room password.", ex)
            Catch ex As OperationCanceledException When ct.IsCancellationRequested
                link.Dispose()
                room.ReleaseRouter()
                Throw
            Catch ex As Exception
                link.Dispose()
                room.ReleaseRouter()
                Throw New JoinException("The connection to the host failed: " & ex.Message, ex)
            End Try

            Await room.StartAsync(ct)
            Return room
        End Function

        Private Shared Function EndpointsOf(node As JsonNode) As List(Of IPEndPoint)
            Dim list As New List(Of IPEndPoint)
            Dim arr As JsonArray = TryCast(node, JsonArray)
            If arr Is Nothing Then Return list
            For Each n As JsonNode In arr
                Dim ep As IPEndPoint = Nothing
                If n IsNot Nothing AndAlso n.GetValueKind() = System.Text.Json.JsonValueKind.String AndAlso NetUtil.TryParseEndpoint(n.GetValue(Of String)(), ep) Then list.Add(ep)
            Next
            Return list
        End Function

        Private Shared Function ToArray(items As IEnumerable(Of String)) As JsonArray
            Dim a As New JsonArray()
            For Each s As String In items.Distinct()
                a.Add(s)
            Next
            Return a
        End Function

        Private Class RouterResult
            Public Link As Stream
            Public Via As String = ""
            Public HostAnswered As Boolean
            Public Upnp As UpnpPortMapper
        End Class

        Private _upnp As UpnpPortMapper

        ''' <summary>Removes the port this guest's router opened (when joining failed or the room ends).</summary>
        Private Sub ReleaseRouter()
            Dim u As UpnpPortMapper = Interlocked.Exchange(_upnp, Nothing)
            If u IsNot Nothing Then Task.Run(Function() u.UnmapAsync())
        End Sub

        ''' <summary>
        ''' When neither side can simply connect: asks the host (through signalling) to work with us, then tries at once
        ''' (the first that works wins):
        '''  1. UDP through both routers (QUIC): each side sends to the other's exact public UDP port, then they connect.
        '''  2. TCP through both routers (both connect to each other at the same moment), IPv4 and IPv6.
        '''  3. The host connects back to us: we listen, and ask our own router to open the port (UPnP).
        ''' </summary>
        Private Shared Async Function ThroughRoutersAsync(signal As Signaling, hostCandidates As List(Of IPEndPoint), progress As Action(Of String), outerCt As CancellationToken,
                                                          Optional udpOnly As Boolean = False) As Task(Of RouterResult)
            progress?.Invoke("Opening a direct path through both routers...")
            Dim res As New RouterResult()
            Using cts As CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(outerCt)
                cts.CancelAfter(TimeSpan.FromSeconds(35))
                Dim ct As CancellationToken = cts.Token

                ' TCP port: listened on (host connecting back) and used for the simultaneous connects
                Dim listener4 As TcpListener = Nothing, listener6 As TcpListener = Nothing
                Dim localPort As Integer = 0
                For attempt As Integer = 1 To 5
                    Try
                        listener4 = New TcpListener(IPAddress.Any, 0)
                        listener4.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
                        listener4.Start()
                        localPort = CType(listener4.LocalEndpoint, IPEndPoint).Port
                        Exit For
                    Catch ex As SocketException
                        listener4 = Nothing
                    End Try
                Next
                Try
                    listener6 = New TcpListener(IPAddress.IPv6Any, localPort)
                    listener6.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
                    listener6.Server.DualMode = False
                    listener6.Start()
                Catch ex As Exception
                    listener6 = Nothing
                End Try

                Dim upnp As New UpnpPortMapper()
                Dim upnpTask As Task(Of String) = Task.Run(Async Function()
                                                               Using t As New CancellationTokenSource(6000)
                                                                   Using l = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Token)
                                                                       Return Await upnp.MapAsync(localPort, l.Token)
                                                                   End Using
                                                               End Using
                                                           End Function)

                ' UDP socket: its public port comes from STUN, through this very socket, and the same socket is used afterwards
                Dim udp As UdpClient = NetUtil.NewUdp()
                Dim udpOwned As Boolean = False          ' True once the stream owns it
                Dim udpPort As Integer = CType(udp.Client.LocalEndPoint, IPEndPoint).Port
                Dim pubU As IPEndPoint = Await NetUtil.StunAsync(udp, ct)
                Dim pubIp As IPAddress = If(pubU IsNot Nothing, pubU.Address, Nothing)
                If pubIp Is Nothing Then
                    Dim p As IPEndPoint = Await NetUtil.StunPublicAddressAsync(ct)
                    If p IsNot Nothing Then pubIp = p.Address
                End If

                Dim upnpError As String = "not tried"
                Try
                    upnpError = Await upnpTask
                Catch ex As Exception
                    upnpError = ex.Message
                End Try

                Dim tcpMine As New List(Of String)
                If upnpError = "" AndAlso upnp.ExternalAddress IsNot Nothing Then
                    tcpMine.Add(NetUtil.FormatEndpoint(New IPEndPoint(upnp.ExternalAddress, upnp.MappedPort)))
                    res.Upnp = upnp
                End If
                If pubIp IsNot Nothing Then tcpMine.Add(NetUtil.FormatEndpoint(New IPEndPoint(pubIp, localPort)))
                Dim udpMine As New List(Of String)
                If pubU IsNot Nothing Then udpMine.Add(NetUtil.FormatEndpoint(pubU))
                For Each a As IPAddress In NetUtil.LocalAddresses()
                    tcpMine.Add(NetUtil.FormatEndpoint(New IPEndPoint(a, localPort)))
                    If a.AddressFamily = AddressFamily.InterNetwork Then udpMine.Add(NetUtil.FormatEndpoint(New IPEndPoint(a, udpPort)))
                Next

                ' the host's answer (its UDP address for this join)
                Dim joinId As String = Convert.ToHexString(RandomNumberGenerator.GetBytes(8))
                Dim reply As New TaskCompletionSource(Of JsonObject)(TaskCreationOptions.RunContinuationsAsynchronously)
                AddHandler signal.MessageReceived, Sub(m)
                                                       If Json.Str(m, "k") = "punch" AndAlso Json.Str(m, "j") = joinId Then reply.TrySetResult(m)
                                                   End Sub
                signal.StartListening()
                Await Task.Delay(400, ct)          ' let the listening connection open before the host can answer

                If udpOnly Then
                    listener4?.Stop() : listener6?.Stop()
                    listener4 = Nothing : listener6 = Nothing
                    tcpMine.Clear()
                End If
                Dim j As New JsonObject()
                j("k") = "join" : j("j") = joinId
                j("c") = ToArray(tcpMine)
                j("u") = ToArray(udpMine)
                Try
                    Await signal.PublishAsync(j, ct)
                Catch ex As Exception
                    Log.Write("Could not ask the host to connect", ex)
                End Try
                Log.Write("Join request sent. TCP " & String.Join(", ", tcpMine) & " | UDP " & String.Join(", ", udpMine) & " | UPnP: " & If(upnpError = "", "open", upnpError))

                Dim winner As New TaskCompletionSource(Of (Link As Stream, Via As String))(TaskCreationOptions.RunContinuationsAsynchronously)
                Dim offer As Action(Of Stream, String) = Sub(s, v)
                                                             If Not winner.TrySetResult((s, v)) Then s.Dispose()
                                                         End Sub

                ' 3. the host connects back
                For Each l As TcpListener In {listener4, listener6}
                    If l Is Nothing Then Continue For
                    Dim lst As TcpListener = l
                    Dim unusedAccept As Task = Task.Run(Async Function()
                                                            Try
                                                                Dim s As Socket = Await lst.AcceptSocketAsync(ct)
                                                                s.NoDelay = True
                                                                offer(New NetworkStream(s, ownsSocket:=True), s.RemoteEndPoint.ToString() & " (the host connected back)")
                                                            Catch
                                                            End Try
                                                        End Function)
                Next

                ' 2. TCP through both routers, IPv4 and IPv6
                Dim unusedTcp As Task = Task.Run(Async Function()
                                                     If udpOnly Then Return
                                                     Try
                                                         Dim s As Socket = Await NetUtil.PunchAsync(hostCandidates, localPort, 25000, ct)
                                                         If s IsNot Nothing Then offer(New NetworkStream(s, ownsSocket:=True), s.RemoteEndPoint.ToString() & " (TCP through both routers)")
                                                     Catch
                                                     End Try
                                                 End Function)

                ' 1. UDP through both routers: punch towards the host's UDP address for this join (it comes in the host's
                '    answer; the host's own punches may even arrive first) and run the reliable stream over that socket
                Dim hostUdp As New List(Of IPEndPoint)
                Dim unusedReply As Task = reply.Task.ContinueWith(Sub(t)
                                                                      If t.Status <> TaskStatus.RanToCompletion Then Return
                                                                      res.HostAnswered = True
                                                                      SyncLock hostUdp
                                                                          hostUdp.AddRange(EndpointsOf(t.Result("u")))
                                                                      End SyncLock
                                                                  End Sub)
                Dim udpTask As Task = Task.Run(Async Function()
                                                   Try
                                                       Dim found As IPEndPoint = Await UdpLink.PunchAsync(udp, Function()
                                                                                                                  SyncLock hostUdp
                                                                                                                      Return hostUdp.ToList()
                                                                                                                  End SyncLock
                                                                                                              End Function, joinId, "G"c, 30000, ct)
                                                       If found Is Nothing Then Return
                                                       udpOwned = True
                                                       offer(UdpLink.OpenStream(udp, found, joinId), NetUtil.FormatEndpoint(found) & " (UDP through both routers)")
                                                   Catch ex As Exception
                                                       If Not ct.IsCancellationRequested Then Log.Write("UDP path failed", ex)
                                                   End Try
                                               End Function)

                Dim done As Task = Await Task.WhenAny(winner.Task, Task.Delay(Timeout.Infinite, ct).ContinueWith(Sub(t) Return))
                If reply.Task.IsCompletedSuccessfully Then res.HostAnswered = True
                If winner.Task.IsCompletedSuccessfully Then
                    res.Link = winner.Task.Result.Link
                    res.Via = winner.Task.Result.Via
                End If
                cts.Cancel()
                winner.TrySetCanceled()
                Try
                    listener4?.Stop()
                    listener6?.Stop()
                    If Not udpOwned Then udp.Dispose()
                Catch
                End Try
                Log.Write(If(res.Link Is Nothing, "No path to the host worked (host answered: " & res.HostAnswered & ")", "Path to the host: " & res.Via))
                If res.Link Is Nothing Then
                    If res.Upnp IsNot Nothing Then Await upnp.UnmapAsync()
                    res.Upnp = Nothing
                    outerCt.ThrowIfCancellationRequested()
                ElseIf Not res.Via.Contains("connected back") AndAlso res.Upnp IsNot Nothing Then
                    ' the port on our router wasn't needed
                    Await upnp.UnmapAsync()
                    res.Upnp = Nothing
                End If
                Return res
            End Using
        End Function

        Private Async Function StartAsync(ct As CancellationToken) As Task
            _welcome = New TaskCompletionSource(Of Boolean)(TaskCreationOptions.RunContinuationsAsynchronously)
            AddHandler _peer.JsonReceived, AddressOf OnJson
            AddHandler _peer.BinaryReceived, AddressOf OnBinary
            AddHandler _peer.Closed, AddressOf OnClosed
            _peer.Start()
            Dim hello As JsonObject = Json.Msg("hello")
            hello("name") = MyName
            hello("ver") = GetType(GuestRoom).Assembly.GetName().Version.ToString(3)
            _peer.SendJson(hello)
            SendPing()
            Dim done As Task = Await Task.WhenAny(_welcome.Task, Task.Delay(15000, ct))
            If done IsNot _welcome.Task Then
                _peer.Close("no welcome")
                Throw New JoinException("The host did not answer.")
            End If
            If Not _welcome.Task.Result Then Throw New JoinException("The host closed the connection.")
            _proxy = New StreamProxy(Me)
            _proxy.Start()
            ' keep the clock exact: a few quick pings first, then every 2 seconds
            Dim loopCt As CancellationToken = _cts.Token
            Dim unused As Task = Task.Run(Async Function()
                                              Dim n As Integer = 0
                                              While Not loopCt.IsCancellationRequested
                                                  SendPing()
                                                  If (DateTime.UtcNow - _peer.LastReceived).TotalSeconds > 25 Then
                                                      _peer.Close("The host stopped answering.")
                                                      Exit While
                                                  End If
                                                  n += 1
                                                  Try
                                                      Await Task.Delay(If(n < 6, 300, 2000), loopCt)
                                                  Catch
                                                      Exit While
                                                  End Try
                                              End While
                                          End Function)
        End Function

        Private Sub SendPing()
            Dim p As JsonObject = Json.Msg("ping")
            p("c") = LocalMs()
            _peer.SendJson(p)
        End Sub

        ' ---------- from the host ----------

        Private Sub OnJson(peer As PeerConnection, m As JsonObject)
            Select Case Json.Str(m, "t")
                Case "welcome"
                    SyncLock Gate
                        MyId = CInt(Json.Int(m, "you"))
                        Dim r As JsonObject = TryCast(m("room"), JsonObject)
                        If r IsNot Nothing Then _state = RoomState.FromJson(r)
                        Dim p As JsonObject = TryCast(m("pb"), JsonObject)
                        If p IsNot Nothing Then _pb = Playback.FromJson(p)
                        Dim s As JsonObject = TryCast(m("subs"), JsonObject)
                        If s IsNot Nothing Then _subs = SubtitleState.FromJson(s)
                        Dim me1 As Member = _state.FindMember(MyId)
                        If me1 IsNot Nothing Then MyName = me1.Name
                    End SyncLock
                    _welcome?.TrySetResult(True)
                    OnRoomChanged()
                    OnPlaybackChanged()
                    OnSubtitlesChanged()
                Case "pong"
                    _clock.AddSample(Json.Int(m, "c"), Json.Int(m, "h"), LocalMs())
                Case "room"
                    SyncLock Gate
                        _state = RoomState.FromJson(m)
                    End SyncLock
                    OnRoomChanged()
                Case "pb"
                    SyncLock Gate
                        _pb = Playback.FromJson(m)
                    End SyncLock
                    OnPlaybackChanged()
                Case "subs"
                    SyncLock Gate
                        _subs = SubtitleState.FromJson(m)
                    End SyncLock
                    OnSubtitlesChanged()
                Case "chat"
                    OnChat(Json.Str(m, "name"), Json.Str(m, "text"), False)
                Case "react"
                    OnReaction(Json.Str(m, "name"), Json.Str(m, "e"))
                Case "act"
                    OnActivity(Json.Str(m, "text"))
                Case "err"
                    OnActivity(Json.Str(m, "text"))
                Case "rerr"
                    _proxy?.OnRequestDone(Json.Int(m, "id"), Json.Str(m, "text", "error"))
                Case "bye"
                    _byeReason = Json.Str(m, "reason")
                    peer.Close(_byeReason)
            End Select
        End Sub

        Private _byeReason As String

        Private Sub OnBinary(peer As PeerConnection, kind As Byte, data As Byte())
            If kind = PeerConnection.TypeData AndAlso data.Length >= 16 Then
                Dim reqId As Long = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(0, 8))
                Dim offset As Long = BinaryPrimitives.ReadInt64BigEndian(data.AsSpan(8, 8))
                If offset < 0 Then
                    _proxy?.OnRequestDone(reqId, Nothing)       ' end of this request
                Else
                    _proxy?.OnData(reqId, offset, data, 16)
                End If
            ElseIf kind = PeerConnection.TypeVoice AndAlso data.Length > 4 Then
                Dim from As Integer = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(0, 4))
                OnVoice(from, data.AsSpan(4).ToArray())
            End If
        End Sub

        Private Sub OnClosed(peer As PeerConnection, reason As String)
            _welcome?.TrySetResult(False)
            If Interlocked.Exchange(_closed, 1) <> 0 Then Return
            ReleaseRouter()
            _cts.Cancel()
            _proxy?.Dispose()
            OnDisconnected(If(_byeReason, "Lost the connection to the host (" & reason & ")."))
        End Sub

        ' ---------- to the host ----------

        Friend Sub RequestRange(reqId As Long, itemId As Integer, offset As Long, length As Long)
            Dim m As JsonObject = Json.Msg("req")
            m("id") = reqId : m("item") = itemId : m("off") = offset : m("len") = length
            _peer.SendJson(m)
        End Sub

        Friend Sub CancelRange(reqId As Long)
            Dim m As JsonObject = Json.Msg("cancel")
            m("id") = reqId
            _peer.SendJson(m)
        End Sub

        Public Overrides Sub Command(action As String, Optional pos As Double = 0)
            Dim m As JsonObject = Json.Msg("cmd")
            m("a") = action : m("pos") = pos
            _peer.SendJson(m)
        End Sub

        Public Overrides Sub SendChat(text As String)
            Dim t As String = CleanChat(text)
            If t = "" Then Return
            Dim m As JsonObject = Json.Msg("chat")
            m("text") = t
            _peer.SendJson(m)
            OnChat(MyName, t, True)
        End Sub

        Public Overrides Sub SendReaction(emoji As String)
            If Not Reactions.Contains(emoji) Then Return
            Dim m As JsonObject = Json.Msg("react")
            m("e") = emoji
            _peer.SendJson(m)
            OnReaction(MyName, emoji)
        End Sub

        Public Overrides Sub SetReady(ready As Boolean)
            Dim m As JsonObject = Json.Msg("ready")
            m("v") = ready
            _peer.SendJson(m)
        End Sub

        Public Overrides Sub ReportBuffering(buffering As Boolean)
            Dim m As JsonObject = Json.Msg("buf")
            m("v") = buffering
            _peer.SendJson(m)
        End Sub

        Public Overrides Sub ReportHasFile(hasFile As Boolean)
            Dim m As JsonObject = Json.Msg("file")
            m("v") = hasFile
            _peer.SendJson(m)
        End Sub

        Public Overrides Sub SendVoice(data As Byte())
            _peer?.SendVoice(data)
        End Sub

        Public Overrides Sub Close()
            If _peer Is Nothing Then Return
            If Not _peer.IsClosed Then
                _byeReason = "You left the room."
                _peer.SendJson(Json.Msg("bye"))
                Dim p As PeerConnection = _peer
                Task.Delay(200).ContinueWith(Sub(t) p.Close("left"))
            End If
        End Sub
    End Class

End Namespace

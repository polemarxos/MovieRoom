Option Strict On
Imports System.Buffers.Binary
Imports System.Collections.Generic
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

            Dim socket As Socket = Nothing
            If hostCandidates.Count > 0 Then
                progress?.Invoke("Connecting to the host...")
                socket = Await NetUtil.ConnectFirstAsync(hostCandidates, 4000, ct)
            End If

            Dim signal As Signaling = Nothing
            Try
                If socket Is Nothing Then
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
                    If offer Is Nothing AndAlso hostCandidates.Count = 0 Then
                        Throw New JoinException("No open room with this code was found. Check the code, and that the host's room is still open.")
                    End If
                    If offer IsNot Nothing Then
                        Dim arr As JsonArray = TryCast(offer("c"), JsonArray)
                        If arr IsNot Nothing Then
                            For Each n As JsonNode In arr
                                Dim ep As IPEndPoint = Nothing
                                If n IsNot Nothing AndAlso NetUtil.TryParseEndpoint(n.GetValue(Of String)(), ep) AndAlso Not hostCandidates.Contains(ep) Then hostCandidates.Add(ep)
                            Next
                        End If
                        progress?.Invoke("Connecting to the host...")
                        socket = Await NetUtil.ConnectFirstAsync(hostCandidates, 4000, ct)
                    End If

                    If socket Is Nothing Then
                        socket = Await PunchAsync(signal, hostCandidates, progress, ct)
                    End If
                End If
            Finally
                If signal IsNot Nothing Then signal.Dispose()
            End Try

            If socket Is Nothing Then
                Throw New JoinException("Couldn't connect to the host. Both routers blocked the direct connection " &
                                        "(UPnP is off on the host's router and the connection couldn't be punched through). " &
                                        "Try turning on UPnP in the host's router, or join from another network.")
            End If

            room._ConnectedVia = socket.RemoteEndPoint.ToString()
            progress?.Invoke("Checking the room password...")
            Dim stream As New NetworkStream(socket, ownsSocket:=True)
            Try
                Using t As New CancellationTokenSource(15000)
                    Using linked = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Token)
                        room._peer = Await SecureChannel.HandshakeAsync(stream, PeerRole.Guest, key, linked.Token)
                    End Using
                End Using
            Catch ex As System.Security.Authentication.AuthenticationException
                stream.Dispose()
                Throw New JoinException("Wrong room password.", ex)
            Catch ex As OperationCanceledException When ct.IsCancellationRequested
                stream.Dispose()
                Throw
            Catch ex As Exception
                stream.Dispose()
                Throw New JoinException("The connection to the host failed: " & ex.Message, ex)
            End Try

            Await room.StartAsync(ct)
            Return room
        End Function

        ''' <summary>Tells the host (through signalling) where to punch to, and punches towards it at the same time.</summary>
        Private Shared Async Function PunchAsync(signal As Signaling, hostCandidates As List(Of IPEndPoint), progress As Action(Of String), ct As CancellationToken) As Task(Of Socket)
            progress?.Invoke("Opening a direct path through both routers...")
            ' a free local port: the same number is used for STUN's mapping guess and for the TCP attempts
            Dim localPort As Integer
            Using probe As New Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp)
                probe.Bind(New IPEndPoint(IPAddress.Any, 0))
                localPort = CType(probe.LocalEndPoint, IPEndPoint).Port
            End Using
            Dim mine As New List(Of String)
            Dim pub As IPEndPoint = Await NetUtil.StunPublicAddressAsync(ct)
            If pub IsNot Nothing Then mine.Add(NetUtil.FormatEndpoint(New IPEndPoint(pub.Address, localPort)))
            For Each a As IPAddress In NetUtil.LocalAddresses()
                mine.Add(NetUtil.FormatEndpoint(New IPEndPoint(a, localPort)))
            Next
            Dim joinId As String = Convert.ToHexString(RandomNumberGenerator.GetBytes(8))
            Dim j As New JsonObject()
            j("k") = "join" : j("j") = joinId
            Dim arr As New JsonArray()
            For Each s As String In mine
                arr.Add(s)
            Next
            j("c") = arr
            Try
                Await signal.PublishAsync(j, ct)
            Catch ex As Exception
                Log.Write("Could not ask the host to punch", ex)
                Return Nothing
            End Try
            ' IPv6 is not punched from a fixed port (no NAT there); only IPv4 targets
            Dim targets As List(Of IPEndPoint) = hostCandidates.Where(Function(e) e.AddressFamily = AddressFamily.InterNetwork).ToList()
            Return Await NetUtil.PunchAsync(targets, localPort, 20000, ct)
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

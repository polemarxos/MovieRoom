Option Strict On
Imports System.Buffers.Binary
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Authentication
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    Public Class HostOptions
        Public Mode As RoomMode = RoomMode.Stream
        Public Password As String = ""
        Public HostOnly As Boolean
        Public AutoPause As Boolean = True
        Public Port As Integer = 47800
        Public SignalServer As String = "https://ntfy.sh"
        ''' <summary>Shown in the rooms list.</summary>
        Public RoomName As String = ""
        ''' <summary>Announce the room to MovieRoom apps on the same local network.</summary>
        Public ShowOnLan As Boolean = True
        ''' <summary>List the room publicly: anyone using MovieRoom can see it and join (a password keeps strangers out).</summary>
        Public ShowPublic As Boolean
        ''' <summary>Tests: no UPnP, STUN or signalling (local connections only).</summary>
        Public LocalOnly As Boolean
        ''' <summary>Tests: use signalling even with LocalOnly, and don't publish any address (forces the paths through the routers).</summary>
        Public TestRoutersOnly As Boolean
    End Class

    ''' <summary>The host's side: accepts guests, keeps the clock, relays chat and voice, and sends the movie in Stream mode.</summary>
    Public Class HostRoom
        Inherits Room

        Private ReadOnly _opt As HostOptions
        Private ReadOnly _roomKey As Byte()
        Private _listener As TcpListener
        Private _listener6 As TcpListener
        Private ReadOnly _peers As New ConcurrentDictionary(Of Integer, PeerConnection)
        Private _nextMemberId As Integer = 1
        Private _nextItemId As Integer = 1
        Private ReadOnly _cts As New CancellationTokenSource()
        Private _upnp As UpnpPortMapper
        Private _signal As Signaling
        Private ReadOnly _candidates As New List(Of String)
        Private ReadOnly _serving As New ConcurrentDictionary(Of String, CancellationTokenSource)
        Private _closed As Boolean
        Private ReadOnly _punchedJoins As New HashSet(Of String)
        Private _countdown As CancellationTokenSource

        Public ReadOnly Property ListenPort As Integer
        Public ReadOnly Property UpnpStatus As String = ""
        Public ReadOnly Property Options As HostOptions
            Get
                Return _opt
            End Get
        End Property

        Public Sub New(name As String, opt As HostOptions, Optional code As String = Nothing)
            _opt = opt
            Me.Code = If(code, RoomCode.NewCode())
            MyName = CleanName(name)
            MyId = 0
            _roomKey = RoomCode.RoomKey(Me.Code, opt.Password)
            _state.Mode = opt.Mode
            _state.HostOnly = opt.HostOnly
            _state.AutoPause = opt.AutoPause
            _state.Members.Add(New Member With {.Id = 0, .Name = MyName, .IsHost = True})
            _pb.HostMs = HostNowMs()
        End Sub

        Public Overrides Function HostNowMs() As Long
            Return LocalMs()
        End Function

        ' ---------- the rooms list ----------

        Private _lanUdp As UdpClient

        Public ReadOnly Property RoomName As String
            Get
                Return If(String.IsNullOrWhiteSpace(_opt.RoomName), MyName & "'s room", _opt.RoomName.Trim())
            End Get
        End Property

        ''' <summary>How the room appears in other people's rooms list.</summary>
        Public Function Info() As RoomInfo
            Dim r As New RoomInfo With {.Code = Code, .Name = RoomName, .HostName = MyName, .Locked = _opt.Password <> ""}
            SyncLock Gate
                r.Mode = _state.Mode
                r.People = _state.Members.Count
                Dim it As PlaylistItem = _state.FindItem(_pb.ItemId)
                r.Title = If(it Is Nothing, "", IO.Path.GetFileNameWithoutExtension(it.Title))
            End SyncLock
            SyncLock _candidates
                r.Candidates = _candidates.Where(Function(c)
                                                     Dim ep As IPEndPoint = Nothing
                                                     Return NetUtil.TryParseEndpoint(c, ep) AndAlso NetUtil.IsPrivateV4(ep.Address)
                                                 End Function).ToList()
            End SyncLock
            Return r
        End Function

        Private Sub AddInfo(o As JsonObject)
            Dim r As RoomInfo = Info()
            o("name") = r.Name : o("host") = r.HostName : o("title") = r.Title : o("lock") = r.Locked : o("n") = r.People
            o("mode") = If(r.Mode = RoomMode.Sync, "sync", "stream")
        End Sub

        Private Sub StartAnnouncing()
            Dim ct As CancellationToken = _cts.Token
            If _opt.ShowOnLan Then
                Try
                    _lanUdp = New UdpClient(AddressFamily.InterNetwork) With {.EnableBroadcast = True}
                Catch ex As Exception
                    Log.Write("Local network announcements unavailable", ex)
                End Try
                If _lanUdp IsNot Nothing Then
                    Task.Run(Async Function()
                                 While Not ct.IsCancellationRequested
                                     Try
                                         Await RoomDirectory.AnnounceLanAsync(_lanUdp, Info())
                                         Await Task.Delay(3000, ct)
                                     Catch ex As OperationCanceledException
                                         Exit While
                                     Catch ex As ObjectDisposedException
                                         Exit While
                                     Catch ex As Exception
                                         Log.Write("Local announcement failed", ex)
                                     End Try
                                 End While
                             End Function)
                End If
            End If
            If _opt.ShowPublic Then
                Task.Run(Async Function()
                             While Not ct.IsCancellationRequested
                                 Try
                                     Await RoomDirectory.PublishPublicAsync(_opt.SignalServer, Info(), ct)
                                 Catch ex As OperationCanceledException
                                     Exit While
                                 Catch ex As Exception
                                     Log.Write("Public listing failed", ex)
                                 End Try
                                 Try
                                     Await Task.Delay(TimeSpan.FromSeconds(60), ct)
                                 Catch
                                     Exit While
                                 End Try
                             End While
                         End Function)
            End If
        End Sub

        ''' <summary>Addresses guests can try (LAN, IPv6, router-forwarded, public).</summary>
        Public Function Candidates() As List(Of String)
            SyncLock _candidates
                Return _candidates.ToList()
            End SyncLock
        End Function

        Public Function InviteText() As String
            Return RoomCode.MakeInvite(Code, Candidates())
        End Function

        ' ---------- starting ----------

        Public Async Function StartAsync() As Task
            Dim ct As CancellationToken = _cts.Token
            _listener = StartListener(AddressFamily.InterNetwork, _opt.Port)
            _ListenPort = CType(_listener.LocalEndpoint, IPEndPoint).Port
            Try
                _listener6 = StartListener(AddressFamily.InterNetworkV6, _ListenPort)
            Catch ex As Exception
                Log.Write("No IPv6 listener", ex)
            End Try
            AcceptLoop(_listener)
            If _listener6 IsNot Nothing Then AcceptLoop(_listener6)

            For Each a As IPAddress In If(_opt.LocalOnly, {IPAddress.Loopback}.ToList(), NetUtil.LocalAddresses())
                AddCandidate(New IPEndPoint(a, _ListenPort))
            Next
            If _opt.LocalOnly AndAlso Not _opt.TestRoutersOnly Then Return
            If _opt.TestRoutersOnly Then
                SyncLock _candidates
                    _candidates.Clear()
                End SyncLock
                StartSignalling(ct)
                Return
            End If

            OnStatus("Asking your router to open a port...")
            _upnp = New UpnpPortMapper()
            Dim upnpTask As Task(Of String) = _upnp.MapAsync(_ListenPort, ct)
            Dim stunTask As Task(Of IPEndPoint) = NetUtil.StunPublicAddressAsync(ct)
            _UpnpStatus = Await upnpTask
            If _UpnpStatus = "" AndAlso _upnp.ExternalAddress IsNot Nothing Then
                AddCandidate(New IPEndPoint(_upnp.ExternalAddress, _upnp.MappedPort), front:=True)
            Else
                Log.Write("UPnP: " & _UpnpStatus)
            End If
            Dim pub As IPEndPoint = Await stunTask
            If pub IsNot Nothing Then AddCandidate(New IPEndPoint(pub.Address, _ListenPort))   ' for hole punching (most routers keep the port)

            StartSignalling(ct)
            StartAnnouncing()
            ' short: it sits in the top bar (the reason is in the log)
            OnStatus(If(_UpnpStatus = "", "Router port open", "Router port closed: friends connect through the routers"))
        End Function

        Private Sub StartSignalling(ct As CancellationToken)
            _signal = New Signaling(_opt.SignalServer, Code)
            AddHandler _signal.MessageReceived, AddressOf OnSignal
            _signal.StartListening()
            Dim publishLoop As Task = Task.Run(Async Function()
                                                   While Not ct.IsCancellationRequested
                                                       Try
                                                           Dim o As New JsonObject()
                                                           o("k") = "offer"
                                                           o("c") = ToJsonArray(Candidates())
                                                           AddInfo(o)
                                                           Await _signal.PublishAsync(o, ct)
                                                       Catch ex As OperationCanceledException
                                                           Exit While
                                                       Catch ex As Exception
                                                           Log.Write("Publishing the room failed", ex)
                                                           OnStatus("Can't reach the signalling service. Friends can still join with the invite link.")
                                                       End Try
                                                       Try
                                                           Await Task.Delay(TimeSpan.FromMinutes(4), ct)
                                                       Catch
                                                           Exit While
                                                       End Try
                                                   End While
                                               End Function)
        End Sub

        Private Function StartListener(family As AddressFamily, port As Integer) As TcpListener
            For Each p As Integer In {port, port + 1, port + 2, 0}
                Dim l As New TcpListener(If(family = AddressFamily.InterNetworkV6, IPAddress.IPv6Any, IPAddress.Any), p)
                Try
                    l.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
                    If family = AddressFamily.InterNetworkV6 Then l.Server.DualMode = False
                    l.Start()
                    Return l
                Catch ex As SocketException
                    If p = 0 Then Throw
                End Try
            Next
            Throw New IOException("No free port")
        End Function

        Private Sub AddCandidate(ep As IPEndPoint, Optional front As Boolean = False)
            Dim s As String = NetUtil.FormatEndpoint(ep)
            SyncLock _candidates
                If _candidates.Contains(s) Then Return
                If front Then _candidates.Insert(0, s) Else _candidates.Add(s)
            End SyncLock
        End Sub

        Private Shared Function ToJsonArray(items As IEnumerable(Of String)) As JsonArray
            Dim a As New JsonArray()
            For Each s As String In items
                a.Add(s)
            Next
            Return a
        End Function

        Private Shared Function EndpointsOf(arr As JsonNode) As List(Of IPEndPoint)
            Dim list As New List(Of IPEndPoint)
            Dim a As JsonArray = TryCast(arr, JsonArray)
            If a Is Nothing Then Return list
            For Each n As JsonNode In a
                Dim ep As IPEndPoint = Nothing
                If n IsNot Nothing AndAlso NetUtil.TryParseEndpoint(n.GetValue(Of String)(), ep) Then list.Add(ep)
            Next
            Return list
        End Function

        ''' <summary>
        ''' A guest that couldn't connect directly asks for help: answer with a fresh UDP address for it, then at once
        ''' punch UDP and wait for its QUIC connection, and connect to it over TCP (simultaneous connect, or straight to
        ''' the port its router opened).
        ''' </summary>
        Private Sub OnSignal(m As JsonObject)
            If Json.Str(m, "k") <> "join" Then Return
            HandleJoin(m)
        End Sub

        ''' <summary>Friend for the tests (they call it without signalling).</summary>
        Friend Sub HandleJoin(m As JsonObject)
            Dim joinId As String = Json.Str(m, "j")
            SyncLock _punchedJoins
                If joinId = "" OrElse Not _punchedJoins.Add(joinId) Then Return
            End SyncLock
            Dim tcpTargets As List(Of IPEndPoint) = EndpointsOf(m("c"))
            Dim udpTargets As List(Of IPEndPoint) = EndpointsOf(m("u"))
            Dim wantsUdp As Boolean = udpTargets.Count > 0
            Dim ct As CancellationToken = _cts.Token
            Task.Run(Async Function()
                         Dim udp As UdpClient = Nothing
                         Dim udpPort As Integer = 0
                         Try
                             Dim reply As New JsonObject()
                             reply("k") = "punch" : reply("j") = joinId
                             reply("c") = ToJsonArray(Candidates())
                             Dim mine As New List(Of String)
                             If wantsUdp Then
                                 udp = NetUtil.NewUdp()
                                 udpPort = CType(udp.Client.LocalEndPoint, IPEndPoint).Port
                                 Dim pub As IPEndPoint = If(_opt.LocalOnly, Nothing, Await NetUtil.StunAsync(udp, ct))
                                 If pub IsNot Nothing Then mine.Add(NetUtil.FormatEndpoint(pub))
                                 For Each a As IPAddress In If(_opt.LocalOnly, {IPAddress.Loopback}.ToList(), NetUtil.LocalAddresses())
                                     If a.AddressFamily = AddressFamily.InterNetwork Then mine.Add(NetUtil.FormatEndpoint(New IPEndPoint(a, udpPort)))
                                 Next
                             End If
                             reply("u") = ToJsonArray(mine)
                             LastJoinUdpPort = udpPort
                             If _signal IsNot Nothing Then Await _signal.PublishAsync(reply, ct)
                             Log.Write("Helping a guest connect. Its TCP " & String.Join(", ", tcpTargets) & " | UDP " & String.Join(", ", udpTargets) & " | ours UDP " & String.Join(", ", mine))

                             Dim tcpTask As Task = Task.Run(Async Function()
                                                                Dim s As Socket = Await NetUtil.PunchAsync(tcpTargets, _ListenPort, 25000, ct)
                                                                If s IsNot Nothing Then
                                                                    s.NoDelay = True
                                                                    Log.Write("Reached the guest over TCP: " & s.RemoteEndPoint.ToString())
                                                                    Await AcceptStreamAsync(New NetworkStream(s, ownsSocket:=True), s.RemoteEndPoint.ToString())
                                                                End If
                                                            End Function)
                             If udp IsNot Nothing Then
                                 Dim found As IPEndPoint = Await UdpLink.PunchAsync(udp, Function() udpTargets, joinId, "H"c, 30000, ct)
                                 If found IsNot Nothing Then
                                     Log.Write("Reached the guest over UDP: " & found.ToString())
                                     Dim link As Stream = UdpLink.OpenStream(udp, found, joinId)
                                     udp = Nothing          ' the stream owns the socket now
                                     Await AcceptStreamAsync(link, found.ToString() & " (UDP)")
                                 Else
                                     Log.Write("UDP path to the guest: no answer")
                                 End If
                             End If
                             Await tcpTask
                         Catch ex As Exception
                             If Not ct.IsCancellationRequested Then Log.Write("Helping the guest connect failed", ex)
                         Finally
                             udp?.Dispose()
                         End Try
                     End Function)
        End Sub

        ''' <summary>The UDP port opened for the last guest that asked for help (tests).</summary>
        Friend Property LastJoinUdpPort As Integer

        Private Sub AcceptLoop(listener As TcpListener)
            Dim ct As CancellationToken = _cts.Token
            Task.Run(Async Function()
                         While Not ct.IsCancellationRequested
                             Try
                                 Dim s As Socket = Await listener.AcceptSocketAsync(ct)
                                 s.NoDelay = True
                                 Dim unused As Task = AcceptStreamAsync(New NetworkStream(s, ownsSocket:=True), If(s.RemoteEndPoint IsNot Nothing, s.RemoteEndPoint.ToString(), "?"))
                             Catch ex As OperationCanceledException
                                 Exit While
                             Catch ex As ObjectDisposedException
                                 Exit While
                             Catch ex As Exception
                                 Log.Write("Accept failed", ex)
                             End Try
                         End While
                     End Function)
        End Sub

        Private Async Function AcceptStreamAsync(stream As Stream, remote As String) As Task
            Dim peer As PeerConnection
            Try
                Using t As New CancellationTokenSource(15000)
                    Using linked = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token, t.Token)
                        peer = Await SecureChannel.HandshakeAsync(stream, PeerRole.Host, _roomKey, linked.Token)
                    End Using
                End Using
            Catch ex As AuthenticationException
                Log.Write("Rejected " & remote & ": wrong password")
                stream.Dispose()
                Return
            Catch ex As Exception
                Log.Write("Handshake with " & remote & " failed", ex)
                stream.Dispose()
                Return
            End Try
            peer.RemoteDescription = remote
            peer.Tag = -1           ' no member until "hello"
            AddHandler peer.JsonReceived, AddressOf OnPeerJson
            AddHandler peer.BinaryReceived, AddressOf OnPeerBinary
            AddHandler peer.Closed, AddressOf OnPeerClosed
            peer.Start()
            ' a connection that never says hello is dropped
            Dim unused As Task = Task.Run(Async Function()
                                              Await Task.Delay(15000)
                                              If CInt(peer.Tag) < 0 Then peer.Close("no hello")
                                          End Function)
        End Function

        ' ---------- messages from guests ----------

        Private Sub OnPeerJson(peer As PeerConnection, m As JsonObject)
            Dim t As String = Json.Str(m, "t")
            Dim id As Integer = CInt(peer.Tag)
            If id < 0 Then
                If t = "hello" Then Welcome(peer, m)
                Return
            End If
            Select Case t
                Case "ping"
                    Dim r As JsonObject = Json.Msg("pong")
                    r("c") = Json.Int(m, "c") : r("h") = HostNowMs()
                    peer.SendJson(r)
                Case "cmd"
                    HandleCommand(id, Json.Str(m, "a"), Json.Num(m, "pos"))
                Case "chat"
                    Dim text As String = CleanChat(Json.Str(m, "text"))
                    If text <> "" Then RelayChat(id, text)
                Case "react"
                    Dim e As String = Json.Str(m, "e")
                    If Reactions.Contains(e) Then RelayReaction(id, e)
                Case "ready"
                    SetMemberReady(id, Json.Bool(m, "v"))
                Case "buf"
                    SetMemberBuffering(id, Json.Bool(m, "v"))
                Case "file"
                    SetMemberHasFile(id, Json.Bool(m, "v"))
                Case "req"
                    StartServing(peer, m)
                Case "cancel"
                    Dim cts As CancellationTokenSource = Nothing
                    If _serving.TryRemove(id & ":" & Json.Int(m, "id"), cts) Then cts.Cancel()
                Case "bye"
                    peer.Close("left")
            End Select
        End Sub

        Private Sub Welcome(peer As PeerConnection, hello As JsonObject)
            Dim m As Member
            SyncLock Gate
                m = New Member With {.Id = _nextMemberId, .Name = UniqueName(CleanName(Json.Str(hello, "name")))}
                _nextMemberId += 1
                m.Ready = Not _state.ReadyCheck
                m.HasFile = (_state.Mode = RoomMode.Stream)
                _state.Members.Add(m)
            End SyncLock
            peer.Tag = m.Id
            _peers(m.Id) = peer
            Dim w As JsonObject = Json.Msg("welcome")
            SyncLock Gate
                w("you") = m.Id
                w("code") = Code
                w("room") = _state.ToJson()
                w("pb") = _pb.ToJson()
                w("subs") = _subs.ToJson()
            End SyncLock
            peer.SendJson(w)
            Log.Write(m.Name & " joined from " & peer.RemoteDescription)
            BroadcastRoom()
            Activity(m.Name & " joined")
        End Sub

        Private Function UniqueName(name As String) As String
            Dim n As String = name
            Dim i As Integer = 2
            While _state.Members.Any(Function(x) x.Name.Equals(n, StringComparison.OrdinalIgnoreCase))
                n = name & " " & i
                i += 1
            End While
            Return n
        End Function

        Private Sub OnPeerClosed(peer As PeerConnection, reason As String)
            Dim id As Integer = CInt(peer.Tag)
            If id < 0 Then Return
            Dim removed As PeerConnection = Nothing
            _peers.TryRemove(id, removed)
            For Each key As String In _serving.Keys.Where(Function(k) k.StartsWith(id & ":")).ToList()
                Dim cts As CancellationTokenSource = Nothing
                If _serving.TryRemove(key, cts) Then cts.Cancel()
            Next
            Dim name As String = ""
            SyncLock Gate
                Dim m As Member = _state.FindMember(id)
                If m Is Nothing Then Return
                name = m.Name
                _state.Members.Remove(m)
            End SyncLock
            Log.Write(name & " left: " & reason)
            If _closed Then Return
            BroadcastRoom()
            Activity(name & " left")
            CheckBuffering()
            CheckReady()
        End Sub

        Private Sub OnPeerBinary(peer As PeerConnection, kind As Byte, data As Byte())
            Dim id As Integer = CInt(peer.Tag)
            If id < 0 OrElse kind <> PeerConnection.TypeVoice OrElse data.Length > 4000 Then Return
            RelayVoice(id, data)
        End Sub

        ' ---------- sending ----------

        Private Sub Broadcast(msg As JsonObject, Optional exceptId As Integer = -1)
            ' SendJson serialises right away, so one object can go to everyone
            For Each kv In _peers
                If kv.Key = exceptId Then Continue For
                kv.Value.SendJson(msg)
            Next
        End Sub

        Private Sub BroadcastRoom()
            Dim msg As JsonObject
            SyncLock Gate
                msg = _state.ToJson()
            End SyncLock
            Broadcast(msg)
            OnRoomChanged()
        End Sub

        Private Sub BroadcastPlayback()
            Dim msg As JsonObject
            SyncLock Gate
                msg = _pb.ToJson()
            End SyncLock
            Broadcast(msg)
            OnPlaybackChanged()
        End Sub

        Private Sub Activity(text As String)
            Dim m As JsonObject = Json.Msg("act")
            m("text") = text
            Broadcast(m)
            OnActivity(text)
        End Sub

        Private Sub RelayChat(fromId As Integer, text As String)
            Dim name As String = MemberName(fromId)
            Dim m As JsonObject = Json.Msg("chat")
            m("from") = fromId : m("name") = name : m("text") = text
            Broadcast(m, fromId)
            OnChat(name, text, fromId = MyId)
        End Sub

        Private Sub RelayReaction(fromId As Integer, e As String)
            Dim name As String = MemberName(fromId)
            Dim m As JsonObject = Json.Msg("react")
            m("name") = name : m("e") = e
            Broadcast(m, fromId)
            OnReaction(name, e)
        End Sub

        Private Sub RelayVoice(fromId As Integer, data As Byte())
            Dim framed(data.Length + 3) As Byte
            BinaryPrimitives.WriteInt32BigEndian(framed.AsSpan(0, 4), fromId)
            Buffer.BlockCopy(data, 0, framed, 4, data.Length)
            For Each kv In _peers
                If kv.Key <> fromId Then kv.Value.SendVoice(framed)
            Next
            If fromId <> MyId Then OnVoice(fromId, data)
        End Sub

        ' ---------- playback (the room's clock) ----------

        Private Sub HandleCommand(fromId As Integer, action As String, pos As Double)
            Dim name As String = MemberName(fromId)
            If _state.HostOnly AndAlso fromId <> MyId Then
                Dim p As PeerConnection = Nothing
                If _peers.TryGetValue(fromId, p) Then
                    Dim e As JsonObject = Json.Msg("err")
                    e("text") = "Only the host can control playback in this room."
                    p.SendJson(e)
                End If
                Return
            End If
            Dim text As String = Nothing
            Dim readyCheckEnded As Boolean = False
            SyncLock Gate
                If _pb.ItemId < 0 Then Return
                Dim now As Long = HostNowMs()
                Dim cur As Double = _pb.PositionAt(now)
                Dim item As PlaylistItem = _state.FindItem(_pb.ItemId)
                If action = "toggle" Then action = If(_pb.Playing OrElse _pb.Reason = "buffering", "pause", "play")
                Select Case action
                    Case "play"
                        If _pb.Playing Then Return
                        CancelCountdown()
                        If _state.ReadyCheck Then
                            _state.ReadyCheck = False     ' pressing play skips the ready check
                            readyCheckEnded = True
                        End If
                        _pb.Position = cur : _pb.HostMs = now : _pb.Playing = True : _pb.Reason = ""
                        text = name & " pressed play at " & SyncMath.FormatTime(cur)
                    Case "pause"
                        If Not _pb.Playing AndAlso _pb.Reason = "" Then Return
                        _pb.Position = cur : _pb.HostMs = now : _pb.Playing = False : _pb.Reason = ""
                        text = name & " paused at " & SyncMath.FormatTime(cur)
                    Case "seek"
                        If Double.IsNaN(pos) OrElse pos < 0 Then pos = 0
                        If item IsNot Nothing AndAlso item.Duration > 0 Then pos = Math.Min(pos, Math.Max(0, item.Duration - 1))
                        _pb.Position = pos : _pb.HostMs = now
                        text = name & " jumped to " & SyncMath.FormatTime(pos)
                    Case Else
                        Return
                End Select
            End SyncLock
            If readyCheckEnded Then BroadcastRoom()
            BroadcastPlayback()
            If text IsNot Nothing Then Activity(text)
            CheckBuffering()
        End Sub

        Private Sub SetMemberReady(id As Integer, ready As Boolean)
            SyncLock Gate
                Dim m As Member = _state.FindMember(id)
                If m Is Nothing OrElse m.Ready = ready Then Return
                m.Ready = ready
            End SyncLock
            BroadcastRoom()
            If ready Then Activity(MemberName(id) & " is ready")
            CheckReady()
        End Sub

        Private Sub SetMemberBuffering(id As Integer, buffering As Boolean)
            SyncLock Gate
                Dim m As Member = _state.FindMember(id)
                If m Is Nothing OrElse m.Buffering = buffering Then Return
                m.Buffering = buffering
            End SyncLock
            BroadcastRoom()
            CheckBuffering()
        End Sub

        Private Sub SetMemberHasFile(id As Integer, hasFile As Boolean)
            SyncLock Gate
                Dim m As Member = _state.FindMember(id)
                If m Is Nothing OrElse m.HasFile = hasFile Then Return
                m.HasFile = hasFile
                If Not hasFile Then m.Buffering = False
            End SyncLock
            BroadcastRoom()
            CheckBuffering()
        End Sub

        ''' <summary>Auto-pause: while anyone (with the file) is loading, the room waits; then it carries on by itself.</summary>
        Private Sub CheckBuffering()
            Dim changed As Boolean = False
            Dim text As String = Nothing
            SyncLock Gate
                If Not _state.AutoPause OrElse _pb.ItemId < 0 Then Return
                Dim waitingFor As List(Of Member) = _state.Members.Where(Function(m) m.Buffering AndAlso m.HasFile).ToList()
                Dim now As Long = HostNowMs()
                If waitingFor.Count > 0 AndAlso _pb.Playing Then
                    _pb.Position = _pb.PositionAt(now) : _pb.HostMs = now : _pb.Playing = False : _pb.Reason = "buffering"
                    changed = True
                    text = "Waiting for " & String.Join(", ", waitingFor.Select(Function(m) m.Name)) & "..."
                ElseIf waitingFor.Count = 0 AndAlso Not _pb.Playing AndAlso _pb.Reason = "buffering" Then
                    _pb.HostMs = now : _pb.Playing = True : _pb.Reason = ""
                    changed = True
                End If
            End SyncLock
            If changed Then BroadcastPlayback()
            If text IsNot Nothing Then Activity(text)
        End Sub

        ' ---------- ready check ----------

        Public Sub StartReadyCheck()
            SyncLock Gate
                If _pb.ItemId < 0 Then Return
                CancelCountdown()
                _state.ReadyCheck = True
                For Each m As Member In _state.Members
                    m.Ready = False
                Next
                Dim now As Long = HostNowMs()
                _pb.Position = _pb.PositionAt(now) : _pb.HostMs = now : _pb.Playing = False : _pb.Reason = "ready"
            End SyncLock
            BroadcastRoom()
            BroadcastPlayback()
            Activity("Ready check: press Ready when you're set")
        End Sub

        Public Sub CancelReadyCheck()
            SyncLock Gate
                If Not _state.ReadyCheck Then Return
                _state.ReadyCheck = False
                For Each m As Member In _state.Members
                    m.Ready = False
                Next
                If _pb.Reason = "ready" Then _pb.Reason = ""
            End SyncLock
            BroadcastRoom()
            BroadcastPlayback()
        End Sub

        Private Sub CheckReady()
            Dim go As Boolean
            SyncLock Gate
                go = _state.ReadyCheck AndAlso _state.Members.Count > 0 AndAlso _state.Members.All(Function(m) m.Ready)
                If go Then _state.ReadyCheck = False
            End SyncLock
            If Not go Then Return
            BroadcastRoom()
            StartCountdown()
        End Sub

        Private Sub StartCountdown()
            CancelCountdown()
            Dim cts As New CancellationTokenSource()
            _countdown = cts
            Task.Run(Async Function()
                         Try
                             For i As Integer = 3 To 1 Step -1
                                 Activity("Everyone is ready. Starting in " & i & "...")
                                 Await Task.Delay(1000, cts.Token)
                             Next
                             SyncLock Gate
                                 Dim now As Long = HostNowMs()
                                 _pb.HostMs = now : _pb.Playing = True : _pb.Reason = ""
                             End SyncLock
                             BroadcastPlayback()
                         Catch ex As OperationCanceledException
                         End Try
                     End Function)
        End Sub

        Private Sub CancelCountdown()
            Dim c As CancellationTokenSource = Interlocked.Exchange(_countdown, Nothing)
            If c IsNot Nothing Then c.Cancel()
        End Sub

        ' ---------- playlist ----------

        Public Function AddFiles(paths As IEnumerable(Of String)) As List(Of PlaylistItem)
            Dim added As New List(Of PlaylistItem)
            For Each p As String In paths
                Try
                    Dim fi As New FileInfo(p)
                    If Not fi.Exists Then Continue For
                    Dim item As New PlaylistItem With {.Title = fi.Name, .Size = fi.Length, .LocalPath = fi.FullName,
                                                       .Fingerprint = If(_state.Mode = RoomMode.Sync, FileTools.Fingerprint(fi.FullName), "")}
                    SyncLock Gate
                        item.Id = _nextItemId
                        _nextItemId += 1
                        _state.Playlist.Add(item)
                    End SyncLock
                    added.Add(item)
                Catch ex As Exception
                    Log.Write("Could not add " & p, ex)
                End Try
            Next
            If added.Count > 0 Then
                BroadcastRoom()
                Dim startFirst As Boolean
                SyncLock Gate
                    startFirst = _pb.ItemId < 0
                End SyncLock
                If startFirst Then PlayItem(added(0).Id, autoPlay:=False)
            End If
            Return added
        End Function

        Public Sub RemoveItem(id As Integer)
            Dim wasCurrent As Boolean
            SyncLock Gate
                Dim it As PlaylistItem = _state.FindItem(id)
                If it Is Nothing Then Return
                _state.Playlist.Remove(it)
                wasCurrent = (_pb.ItemId = id)
                If wasCurrent Then
                    _pb = New Playback With {.HostMs = HostNowMs()}
                End If
            End SyncLock
            BroadcastRoom()
            If wasCurrent Then BroadcastPlayback()
        End Sub

        Public Sub MoveItem(id As Integer, delta As Integer)
            SyncLock Gate
                Dim i As Integer = _state.Playlist.FindIndex(Function(p) p.Id = id)
                Dim j As Integer = i + delta
                If i < 0 OrElse j < 0 OrElse j >= _state.Playlist.Count Then Return
                Dim it As PlaylistItem = _state.Playlist(i)
                _state.Playlist.RemoveAt(i)
                _state.Playlist.Insert(j, it)
            End SyncLock
            BroadcastRoom()
        End Sub

        ''' <summary>Starts a playlist item from the beginning (paused when autoPlay is False).</summary>
        Public Sub PlayItem(id As Integer, Optional autoPlay As Boolean = True)
            Dim title As String
            SyncLock Gate
                Dim it As PlaylistItem = _state.FindItem(id)
                If it Is Nothing Then Return
                CancelCountdown()
                _state.ReadyCheck = False
                For Each m As Member In _state.Members
                    m.Buffering = False
                    If _state.Mode = RoomMode.Sync AndAlso Not m.IsHost Then m.HasFile = False
                Next
                _pb = New Playback With {.ItemId = id, .Position = 0, .HostMs = HostNowMs(), .Playing = autoPlay}
                title = it.Title
                ' the subtitles belonged to the previous file
                _subs = New SubtitleState With {.Version = _subs.Version + 1}
            End SyncLock
            BroadcastRoom()
            BroadcastPlayback()
            BroadcastSubs()
            Activity("Now showing: " & title)
        End Sub

        ''' <summary>Called by the window when the host's player reached the end of the file.</summary>
        Public Sub ItemEnded(itemId As Integer)
            Dim nextId As Integer = -1
            SyncLock Gate
                If _pb.ItemId <> itemId Then Return
                Dim i As Integer = _state.Playlist.FindIndex(Function(p) p.Id = itemId)
                If i >= 0 AndAlso i + 1 < _state.Playlist.Count Then nextId = _state.Playlist(i + 1).Id
            End SyncLock
            If nextId >= 0 Then
                PlayItem(nextId)
            Else
                SyncLock Gate
                    Dim now As Long = HostNowMs()
                    _pb.Position = _pb.PositionAt(now) : _pb.HostMs = now : _pb.Playing = False : _pb.Reason = ""
                End SyncLock
                BroadcastPlayback()
                Activity("The end")
            End If
        End Sub

        ''' <summary>The host's player found out how long the file is (used to limit seeks and for the playlist).</summary>
        Public Sub SetDuration(itemId As Integer, seconds As Double)
            SyncLock Gate
                Dim it As PlaylistItem = _state.FindItem(itemId)
                If it Is Nothing OrElse Math.Abs(it.Duration - seconds) < 0.5 Then Return
                it.Duration = seconds
            End SyncLock
            BroadcastRoom()
        End Sub

        ' ---------- room settings ----------

        Public Sub SetHostOnly(v As Boolean)
            SyncLock Gate
                _state.HostOnly = v
            End SyncLock
            BroadcastRoom()
            Activity(If(v, "Only the host controls playback now", "Everyone can control playback now"))
        End Sub

        Public Sub SetAutoPause(v As Boolean)
            SyncLock Gate
                _state.AutoPause = v
            End SyncLock
            BroadcastRoom()
            CheckBuffering()
        End Sub

        Public Sub Kick(id As Integer)
            Dim p As PeerConnection = Nothing
            If id = MyId OrElse Not _peers.TryGetValue(id, p) Then Return
            Dim b As JsonObject = Json.Msg("bye")
            b("reason") = "The host removed you from the room."
            p.SendJson(b)
            Task.Delay(300).ContinueWith(Sub(t) p.Close("kicked"))
        End Sub

        ' ---------- subtitles ----------

        Public Sub SetSubtitleFile(path As String, Optional codePage As Integer = 0)
            Dim data As Byte() = File.ReadAllBytes(path)
            If data.Length > 3 * 1024 * 1024 Then Throw New IOException("The subtitle file is too big (over 3 MB).")
            Dim text As String = FileTools.DecodeSubtitle(data, codePage)
            Dim ext As String = IO.Path.GetExtension(path).TrimStart("."c).ToLowerInvariant()
            If ext = "" Then ext = "srt"
            SyncLock Gate
                _subs = New SubtitleState With {.Kind = "file", .Name = IO.Path.GetFileName(path), .Content = text, .Format = ext, .Version = _subs.Version + 1}
            End SyncLock
            BroadcastSubs()
            Activity("Subtitles: " & IO.Path.GetFileName(path))
        End Sub

        Public Sub SetSubtitleTrack(trackId As Integer, name As String)
            SyncLock Gate
                _subs = New SubtitleState With {.Kind = "track", .TrackId = trackId, .Name = name, .Version = _subs.Version + 1}
            End SyncLock
            BroadcastSubs()
            Activity("Subtitles: " & name)
        End Sub

        Public Sub SubtitlesOff()
            SyncLock Gate
                If _subs.Kind = "none" Then Return
                _subs = New SubtitleState With {.Version = _subs.Version + 1}
            End SyncLock
            BroadcastSubs()
            Activity("Subtitles off")
        End Sub

        Private Sub BroadcastSubs()
            Dim msg As JsonObject
            SyncLock Gate
                msg = _subs.ToJson()
            End SyncLock
            Broadcast(msg)
            OnSubtitlesChanged()
        End Sub

        ' ---------- Stream mode: sending the movie ----------

        Public Const MaxRequest As Long = 8L * 1024 * 1024
        Public Const ChunkSize As Integer = 64 * 1024

        Private Sub StartServing(peer As PeerConnection, m As JsonObject)
            Dim memberId As Integer = CInt(peer.Tag)
            Dim reqId As Long = Json.Int(m, "id")
            Dim itemId As Integer = CInt(Json.Int(m, "item"))
            Dim offset As Long = Json.Int(m, "off")
            Dim length As Long = Math.Min(MaxRequest, Json.Int(m, "len"))
            Dim path As String = Nothing
            SyncLock Gate
                Dim it As PlaylistItem = _state.FindItem(itemId)
                If it IsNot Nothing AndAlso _state.Mode = RoomMode.Stream Then path = it.LocalPath
            End SyncLock
            If path Is Nothing OrElse offset < 0 OrElse length <= 0 Then
                Dim e As JsonObject = Json.Msg("rerr")
                e("id") = reqId : e("text") = "not available"
                peer.SendJson(e)
                Return
            End If
            Dim cts As CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token)
            Dim key As String = memberId & ":" & reqId
            _serving(key) = cts
            Task.Run(Async Function()
                         Try
                             Using fs As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete, ChunkSize, useAsync:=True)
                                 If offset >= fs.Length Then length = 0
                                 fs.Position = offset
                                 Dim left As Long = Math.Min(length, fs.Length - offset)
                                 Dim pos As Long = offset
                                 While left > 0
                                     Dim n As Integer = CInt(Math.Min(ChunkSize, left))
                                     Dim frame(16 + n - 1) As Byte
                                     Dim got As Integer = Await fs.ReadAsync(frame.AsMemory(16, n), cts.Token)
                                     If got <= 0 Then Exit While
                                     BinaryPrimitives.WriteInt64BigEndian(frame.AsSpan(0, 8), reqId)
                                     BinaryPrimitives.WriteInt64BigEndian(frame.AsSpan(8, 8), pos)
                                     If got < n Then Array.Resize(frame, 16 + got)
                                     Await peer.SendDataAsync(frame, cts.Token)
                                     pos += got
                                     left -= got
                                 End While
                             End Using
                             ' the end marker goes behind the data on the same (data) lane, so it can't overtake it
                             Dim endFrame(15) As Byte
                             BinaryPrimitives.WriteInt64BigEndian(endFrame.AsSpan(0, 8), reqId)
                             BinaryPrimitives.WriteInt64BigEndian(endFrame.AsSpan(8, 8), -1L)
                             Await peer.SendDataAsync(endFrame, cts.Token)
                         Catch ex As OperationCanceledException
                         Catch ex As Exception
                             Log.Write("Sending the file failed", ex)
                             Dim e As JsonObject = Json.Msg("rerr")
                             e("id") = reqId : e("text") = ex.Message
                             peer.SendJson(e)
                         Finally
                             Dim removed As CancellationTokenSource = Nothing
                             _serving.TryRemove(key, removed)
                             cts.Dispose()
                         End Try
                     End Function)
        End Sub

        ' ---------- the host's own actions ----------

        Public Overrides Sub Command(action As String, Optional pos As Double = 0)
            HandleCommand(MyId, action, pos)
        End Sub

        Public Overrides Sub SendChat(text As String)
            Dim t As String = CleanChat(text)
            If t <> "" Then RelayChat(MyId, t)
        End Sub

        Public Overrides Sub SendReaction(emoji As String)
            If Reactions.Contains(emoji) Then RelayReaction(MyId, emoji)
        End Sub

        Public Overrides Sub SetReady(ready As Boolean)
            SetMemberReady(MyId, ready)
        End Sub

        Public Overrides Sub ReportBuffering(buffering As Boolean)
            SetMemberBuffering(MyId, buffering)
        End Sub

        Public Overrides Sub SendVoice(data As Byte())
            RelayVoice(MyId, data)
        End Sub

        Public Overrides Sub ReportHasFile(hasFile As Boolean)
            ' the host always has its own files
        End Sub

        ''' <summary>Peers that haven't sent anything for a while are gone (called every few seconds by the window).</summary>
        Public Sub CheckTimeouts()
            For Each kv In _peers
                If (DateTime.UtcNow - kv.Value.LastReceived).TotalSeconds > 25 Then kv.Value.Close("timed out")
            Next
        End Sub

        Public Overrides Sub Close()
            If _closed Then Return
            _closed = True
            Dim b As JsonObject = Json.Msg("bye")
            b("reason") = "The host closed the room."
            Broadcast(b)
            CancelCountdown()
            Try
                _cts.Cancel()
            Catch
            End Try
            Try
                _listener?.Stop()
                _listener6?.Stop()
            Catch
            End Try
            If _signal IsNot Nothing Then
                ' tell the rooms list (recent and public) that the room is gone, without waiting long
                Dim sig As Signaling = _signal
                Dim closedInfo As RoomInfo = Info()
                closedInfo.Closed = True
                Dim t As Task = Task.Run(Async Function()
                                             Using c As New CancellationTokenSource(3000)
                                                 Try
                                                     Dim o As New JsonObject()
                                                     o("k") = "offer" : o("closed") = True
                                                     Await sig.PublishAsync(o, c.Token)
                                                     If _opt.ShowPublic Then Await RoomDirectory.PublishPublicAsync(_opt.SignalServer, closedInfo, c.Token)
                                                 Catch
                                                 End Try
                                             End Using
                                             sig.Dispose()
                                         End Function)
                t.Wait(3500)
            End If
            _lanUdp?.Dispose()
            Dim peers As List(Of PeerConnection) = _peers.Values.ToList()
            Task.Run(Async Function()
                         Await Task.Delay(300)          ' let "bye" go out
                         For Each p As PeerConnection In peers
                             p.Close("room closed")
                         Next
                     End Function)
            If _upnp IsNot Nothing Then
                Try
                    ' on a worker thread: waiting here for code that wants this (UI) thread back would hang
                    Task.Run(Function() _upnp.UnmapAsync()).Wait(3000)
                Catch
                End Try
            End If
        End Sub
    End Class

End Namespace

Option Strict On
Imports System.Buffers.Binary
Imports System.IO
Imports System.Net.Sockets
Imports System.Security.Authentication
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Channels
Imports System.Threading.Tasks

Namespace MovieRoom

    Public Enum PeerRole As Byte
        Host = 1
        Guest = 2
    End Enum

    ''' <summary>
    ''' Handshake for a room connection: a fresh ECDH P-256 key on each side, mixed with the room key (code + password).
    ''' Without the right room key the first encrypted frame can't be read, so a wrong password or an attacker in the
    ''' middle is caught before anything is trusted. Each direction has its own AES-256-GCM key and a frame counter as nonce.
    ''' </summary>
    Public Module SecureChannel

        Private ReadOnly Magic As Byte() = Encoding.ASCII.GetBytes("MVR1")
        Public Const MaxFrame As Integer = 4 * 1024 * 1024

        Public Async Function HandshakeAsync(stream As Stream, role As PeerRole, roomKey As Byte(), ct As CancellationToken) As Task(Of PeerConnection)
            Using ecdh As ECDiffieHellman = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256)
                Dim myPub As Byte() = ecdh.PublicKey.ExportSubjectPublicKeyInfo()
                Dim myNonce As Byte() = RandomNumberGenerator.GetBytes(16)

                Dim hello(4 + 1 + 16 + 2 + myPub.Length - 1) As Byte
                Buffer.BlockCopy(Magic, 0, hello, 0, 4)
                hello(4) = role
                Buffer.BlockCopy(myNonce, 0, hello, 5, 16)
                BinaryPrimitives.WriteUInt16BigEndian(hello.AsSpan(21, 2), CUShort(myPub.Length))
                Buffer.BlockCopy(myPub, 0, hello, 23, myPub.Length)
                Await stream.WriteAsync(hello, ct)
                Await stream.FlushAsync(ct)

                Dim head(22) As Byte
                Await ReadExactAsync(stream, head, ct)
                For i As Integer = 0 To 3
                    If head(i) <> Magic(i) Then Throw New InvalidDataException("This is not a MovieRoom connection.")
                Next
                Dim theirRole As PeerRole = CType(head(4), PeerRole)
                If theirRole = role OrElse (theirRole <> PeerRole.Host AndAlso theirRole <> PeerRole.Guest) Then
                    Throw New InvalidDataException("Both ends of the connection have the same role.")
                End If
                Dim theirNonce(15) As Byte
                Buffer.BlockCopy(head, 5, theirNonce, 0, 16)
                Dim pubLen As Integer = BinaryPrimitives.ReadUInt16BigEndian(head.AsSpan(21, 2))
                If pubLen < 32 OrElse pubLen > 512 Then Throw New InvalidDataException("Bad key from the other side.")
                Dim theirPub(pubLen - 1) As Byte
                Await ReadExactAsync(stream, theirPub, ct)

                Dim agreed As Byte()
                Using other As ECDiffieHellman = ECDiffieHellman.Create()
                    other.ImportSubjectPublicKeyInfo(theirPub, Nothing)
                    agreed = ecdh.DeriveRawSecretAgreement(other.PublicKey)
                End Using

                Dim hostNonce As Byte() = If(role = PeerRole.Host, myNonce, theirNonce)
                Dim guestNonce As Byte() = If(role = PeerRole.Host, theirNonce, myNonce)
                Dim hostPub As Byte() = If(role = PeerRole.Host, myPub, theirPub)
                Dim guestPub As Byte() = If(role = PeerRole.Host, theirPub, myPub)
                Dim info As New MemoryStream()
                info.Write(Encoding.ASCII.GetBytes("movieroom-session-v1"))
                info.Write(hostNonce) : info.Write(guestNonce) : info.Write(hostPub) : info.Write(guestPub)

                Dim okm As Byte() = HKDF.DeriveKey(HashAlgorithmName.SHA256, agreed, 64, roomKey, info.ToArray())
                Dim h2g As Byte() = okm.AsSpan(0, 32).ToArray()
                Dim g2h As Byte() = okm.AsSpan(32, 32).ToArray()
                CryptographicOperations.ZeroMemory(agreed)

                Dim peer As New PeerConnection(stream, If(role = PeerRole.Host, h2g, g2h), If(role = PeerRole.Host, g2h, h2g))

                ' Proof of the room key: each side's first frame. Reading it fails if the keys differ (wrong password).
                Dim proof As New JsonObject()
                proof("t") = "auth"
                Await peer.WriteFrameDirectAsync(PeerConnection.TypeJson, Encoding.UTF8.GetBytes(proof.ToJsonString()), ct)
                Dim first As (Kind As Byte, Data As Byte())
                Try
                    first = Await peer.ReadFrameDirectAsync(ct)
                Catch ex As AuthenticationTagMismatchException
                    Throw New AuthenticationException("Wrong room password.", ex)
                Catch ex As CryptographicException
                    Throw New AuthenticationException("Wrong room password.", ex)
                End Try
                If first.Kind <> PeerConnection.TypeJson OrElse Not Encoding.UTF8.GetString(first.Data).Contains("""auth""") Then
                    Throw New AuthenticationException("The other side did not prove the room key.")
                End If
                Return peer
            End Using
        End Function

        Public Async Function ReadExactAsync(stream As Stream, buffer As Byte(), ct As CancellationToken) As Task
            Dim got As Integer = 0
            While got < buffer.Length
                Dim n As Integer = Await stream.ReadAsync(buffer.AsMemory(got, buffer.Length - got), ct)
                If n = 0 Then Throw New EndOfStreamException("The connection was closed.")
                got += n
            End While
        End Function
    End Module

    ''' <summary>
    ''' An authenticated, encrypted connection to one other app. Messages (JSON), stream data and voice share one TCP
    ''' connection: control messages and voice always go before queued stream data, so chat and sync stay quick while a
    ''' movie is being sent.
    ''' </summary>
    Public Class PeerConnection
        Implements IDisposable

        Public Const TypeJson As Byte = 1
        Public Const TypeData As Byte = 2
        Public Const TypeVoice As Byte = 3

        Private ReadOnly _stream As Stream
        Private ReadOnly _send As AesGcm
        Private ReadOnly _recv As AesGcm
        Private _sendCounter As ULong
        Private _recvCounter As ULong
        Private ReadOnly _control As Channel(Of (Byte, Byte())) = Channel.CreateUnbounded(Of (Byte, Byte()))()
        Private ReadOnly _bulk As Channel(Of (Byte, Byte())) = Channel.CreateBounded(Of (Byte, Byte()))(New BoundedChannelOptions(48) With {.FullMode = BoundedChannelFullMode.Wait})
        Private ReadOnly _cts As New CancellationTokenSource()
        Private _closed As Integer
        Private _controlBacklog As Integer

        Public Event JsonReceived(sender As PeerConnection, msg As JsonObject)
        Public Event BinaryReceived(sender As PeerConnection, kind As Byte, data As Byte())
        Public Event Closed(sender As PeerConnection, reason As String)

        ''' <summary>Free slot for the owner (peer id, name...).</summary>
        Public Property Tag As Object
        Public Property LastReceived As DateTime = DateTime.UtcNow
        Public Property RemoteDescription As String = ""

        Friend Sub New(stream As Stream, sendKey As Byte(), recvKey As Byte())
            _stream = stream
            _send = New AesGcm(sendKey, 16)
            _recv = New AesGcm(recvKey, 16)
        End Sub

        Public ReadOnly Property IsClosed As Boolean
            Get
                Return _closed <> 0
            End Get
        End Property

        Public Sub Start()
            Task.Run(AddressOf ReadLoopAsync)
            Task.Run(AddressOf WriteLoopAsync)
        End Sub

        Private Shared Function MakeNonce(counter As ULong) As Byte()
            Dim n(11) As Byte
            BinaryPrimitives.WriteUInt64BigEndian(n.AsSpan(4), counter)
            Return n
        End Function

        ' ---------- framing ----------
        ' frame = length(4, big endian, of the encrypted body) | body: AES-GCM(kind(1) | data) | tag(16); the length is AAD

        Friend Async Function WriteFrameDirectAsync(kind As Byte, data As Byte(), ct As CancellationToken) As Task
            Dim plain(data.Length) As Byte
            plain(0) = kind
            Buffer.BlockCopy(data, 0, plain, 1, data.Length)
            Dim frame(4 + plain.Length + 16 - 1) As Byte
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(0, 4), plain.Length + 16)
            Dim nonce As Byte() = MakeNonce(_sendCounter)
            _sendCounter += 1UL
            _send.Encrypt(nonce, plain, frame.AsSpan(4, plain.Length), frame.AsSpan(4 + plain.Length, 16), frame.AsSpan(0, 4))
            Await _stream.WriteAsync(frame, ct)
        End Function

        Friend Async Function ReadFrameDirectAsync(ct As CancellationToken) As Task(Of (Kind As Byte, Data As Byte()))
            Dim lenBuf(3) As Byte
            Await SecureChannel.ReadExactAsync(_stream, lenBuf, ct)
            Dim len As Integer = BinaryPrimitives.ReadInt32BigEndian(lenBuf)
            If len < 17 OrElse len > SecureChannel.MaxFrame + 17 Then Throw New InvalidDataException("Bad frame size " & len)
            Dim body(len - 1) As Byte
            Await SecureChannel.ReadExactAsync(_stream, body, ct)
            Dim plain(len - 16 - 1) As Byte
            Dim nonce As Byte() = MakeNonce(_recvCounter)
            _recvCounter += 1UL
            _recv.Decrypt(nonce, body.AsSpan(0, len - 16), body.AsSpan(len - 16, 16), plain, lenBuf)
            Dim data(plain.Length - 2) As Byte
            Buffer.BlockCopy(plain, 1, data, 0, data.Length)
            Return (plain(0), data)
        End Function

        ' ---------- sending ----------

        Public Sub SendJson(msg As JsonObject)
            If IsClosed Then Return
            Interlocked.Increment(_controlBacklog)
            _control.Writer.TryWrite((TypeJson, Encoding.UTF8.GetBytes(msg.ToJsonString())))
        End Sub

        ''' <summary>Voice is dropped instead of queued when the connection is backed up (late audio is useless).</summary>
        Public Sub SendVoice(data As Byte())
            If IsClosed OrElse Volatile.Read(_controlBacklog) > 50 Then Return
            Interlocked.Increment(_controlBacklog)
            _control.Writer.TryWrite((TypeVoice, data))
        End Sub

        ''' <summary>Stream data: waits while too much is already queued, so a file is never read faster than it is sent.</summary>
        Public Async Function SendDataAsync(data As Byte(), ct As CancellationToken) As Task
            If IsClosed Then Throw New IOException("Connection closed")
            Using linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token)
                Await _bulk.Writer.WriteAsync((TypeData, data), linked.Token)
            End Using
        End Function

        ''' <summary>False while the UDP link still has more than a few packets of earlier data waiting to go out.</summary>
        Private Function LinkHasRoom() As Boolean
            Dim u As UdpLinkStream = TryCast(_stream, UdpLinkStream)
            Return u Is Nothing OrElse u.HasRoomForBulk
        End Function

        Private Async Function WriteLoopAsync() As Task
            Try
                Dim ct As CancellationToken = _cts.Token
                While Not ct.IsCancellationRequested
                    Dim item As (Byte, Byte()) = Nothing
                    If _control.Reader.TryRead(item) Then
                        Interlocked.Decrement(_controlBacklog)
                    ElseIf _bulk.Reader.TryPeek(item) AndAlso Not LinkHasRoom() Then
                        ' The UDP link keeps its own send queue: stream data waits here instead of piling up there,
                        ' so chat, sync and voice never sit behind seconds of movie data.
                        Await _stream.FlushAsync(ct)
                        Dim a As Task(Of Boolean) = _control.Reader.WaitToReadAsync(ct).AsTask()
                        Await Task.WhenAny(a, Task.Delay(5, ct))
                        Continue While
                    ElseIf _bulk.Reader.TryRead(item) Then
                    Else
                        Await _stream.FlushAsync(ct)
                        Dim a As Task(Of Boolean) = _control.Reader.WaitToReadAsync(ct).AsTask()
                        Dim b As Task(Of Boolean) = _bulk.Reader.WaitToReadAsync(ct).AsTask()
                        Await Task.WhenAny(a, b)
                        Continue While
                    End If
                    Await WriteFrameDirectAsync(item.Item1, item.Item2, ct)
                End While
            Catch ex As Exception
                Close("send failed: " & ex.Message)
            End Try
        End Function

        Private Async Function ReadLoopAsync() As Task
            Try
                Dim ct As CancellationToken = _cts.Token
                While Not ct.IsCancellationRequested
                    Dim f = Await ReadFrameDirectAsync(ct)
                    LastReceived = DateTime.UtcNow
                    If f.Kind = TypeJson Then
                        Dim o As JsonObject = Nothing
                        Try
                            o = TryCast(JsonNode.Parse(Encoding.UTF8.GetString(f.Data)), JsonObject)
                        Catch
                        End Try
                        If o IsNot Nothing Then RaiseEvent JsonReceived(Me, o)
                    Else
                        RaiseEvent BinaryReceived(Me, f.Kind, f.Data)
                    End If
                End While
            Catch ex As OperationCanceledException
                Close("closed")
            Catch ex As EndOfStreamException
                Close("the other side left")
            Catch ex As Exception
                Close(ex.Message)
            End Try
        End Function

        Public Sub Close(reason As String)
            If Interlocked.Exchange(_closed, 1) <> 0 Then Return
            Try
                _cts.Cancel()
            Catch
            End Try
            Try
                _stream.Dispose()
            Catch
            End Try
            _control.Writer.TryComplete()
            _bulk.Writer.TryComplete()
            RaiseEvent Closed(Me, reason)
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            Close("disposed")
        End Sub
    End Class

End Namespace

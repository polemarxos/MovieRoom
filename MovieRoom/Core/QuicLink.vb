Option Strict On
Imports System.IO
Imports System.Net
Imports System.Net.Quic
Imports System.Net.Security
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Security.Cryptography.X509Certificates
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    ''' <summary>
    ''' Connections over UDP (QUIC), used for hole punching: most home routers let UDP through once both sides have sent
    ''' to each other, which works far more often than TCP. QUIC's own TLS only carries the data; who is who is still
    ''' proved by the room key (SecureChannel runs inside, as on TCP). Needs Windows 11 / Server 2022 or newer.
    ''' </summary>
    Public Module QuicLink

        Private ReadOnly Alpn As New SslApplicationProtocol("movieroom")
        Private _cert As X509Certificate2
        Private ReadOnly CertGate As New Object()

        Public ReadOnly Property Supported As Boolean
            Get
                Try
                    Return QuicListener.IsSupported AndAlso QuicConnection.IsSupported
                Catch
                    Return False
                End Try
            End Get
        End Property

        ''' <summary>A throw-away certificate for QUIC's TLS (exported and loaded again: Windows needs a stored key).</summary>
        Private Function Certificate() As X509Certificate2
            SyncLock CertGate
                If _cert Is Nothing Then
                    Using key As ECDsa = ECDsa.Create(ECCurve.NamedCurves.nistP256)
                        Dim req As New CertificateRequest("CN=MovieRoom", key, HashAlgorithmName.SHA256)
                        Using c As X509Certificate2 = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30))
                            Dim pfx As Byte() = c.Export(X509ContentType.Pfx, "movieroom")
                            _cert = X509CertificateLoader.LoadPkcs12(pfx, "movieroom", X509KeyStorageFlags.Exportable)
                        End Using
                    End Using
                End If
                Return _cert
            End SyncLock
        End Function

        Private Sub Tune(o As QuicConnectionOptions)
            o.DefaultStreamErrorCode = 1
            o.DefaultCloseErrorCode = 2
            o.IdleTimeout = TimeSpan.FromSeconds(60)
            o.KeepAliveInterval = TimeSpan.FromSeconds(5)       ' keeps the routers' UDP mappings open
            o.HandshakeTimeout = TimeSpan.FromSeconds(15)
        End Sub

        ''' <summary>Waits on a UDP port for one QUIC connection and its first stream.</summary>
        Public Async Function AcceptOneAsync(port As Integer, ct As CancellationToken) As Task(Of Stream)
            Dim cert As X509Certificate2 = Certificate()
            Dim opt As New QuicListenerOptions With {
                .ListenEndPoint = New IPEndPoint(IPAddress.Any, port),
                .ApplicationProtocols = New List(Of SslApplicationProtocol) From {Alpn},
                .ConnectionOptionsCallback = Function(incoming, hello, token)
                                                 Dim so As New QuicServerConnectionOptions With {
                                                     .ServerAuthenticationOptions = New SslServerAuthenticationOptions With {
                                                         .ApplicationProtocols = New List(Of SslApplicationProtocol) From {Alpn},
                                                         .ServerCertificate = cert}}
                                                 Tune(so)
                                                 Return ValueTask.FromResult(so)
                                             End Function}
            Dim listener As QuicListener = Await QuicListener.ListenAsync(opt, ct)
            Dim conn As QuicConnection = Nothing
            Dim failure As Exception = Nothing
            Try
                conn = Await listener.AcceptConnectionAsync(ct)
                Dim s As QuicStream = Await conn.AcceptInboundStreamAsync(ct)
                Return New QuicLinkStream(s, conn, listener)
            Catch ex As Exception
                failure = ex
            End Try
            If conn IsNot Nothing Then Await conn.DisposeAsync()
            Await listener.DisposeAsync()
            Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure)
            Return Nothing
        End Function

        ''' <summary>Connects from a given local UDP port (the one the router mapping is for) and opens the stream.</summary>
        Public Async Function ConnectAsync(remote As IPEndPoint, localPort As Integer, ct As CancellationToken) As Task(Of Stream)
            Dim opt As New QuicClientConnectionOptions With {
                .RemoteEndPoint = remote,
                .LocalEndPoint = New IPEndPoint(IPAddress.Any, localPort),
                .ClientAuthenticationOptions = New SslClientAuthenticationOptions With {
                    .ApplicationProtocols = New List(Of SslApplicationProtocol) From {Alpn},
                    .TargetHost = "movieroom",
                    .RemoteCertificateValidationCallback = Function(sender, c, chain, errors) True}}    ' identity is checked by the room key, inside
            Tune(opt)
            Dim conn As QuicConnection = Await QuicConnection.ConnectAsync(opt, ct)
            Dim failure As Exception = Nothing
            Try
                Dim s As QuicStream = Await conn.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct)
                Return New QuicLinkStream(s, conn, Nothing)
            Catch ex As Exception
                failure = ex
            End Try
            Await conn.DisposeAsync()
            Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure)
            Return Nothing
        End Function
    End Module

    ''' <summary>A QUIC stream that also closes its connection (and listener) when it is closed.</summary>
    Public Class QuicLinkStream
        Inherits Stream

        Private ReadOnly _s As QuicStream
        Private ReadOnly _conn As QuicConnection
        Private ReadOnly _listener As QuicListener
        Private _disposed As Integer

        Public Sub New(s As QuicStream, conn As QuicConnection, listener As QuicListener)
            _s = s : _conn = conn : _listener = listener
        End Sub

        Public ReadOnly Property RemoteEndPoint As IPEndPoint
            Get
                Return _conn.RemoteEndPoint
            End Get
        End Property

        Public Overrides ReadOnly Property CanRead As Boolean = True
        Public Overrides ReadOnly Property CanSeek As Boolean = False
        Public Overrides ReadOnly Property CanWrite As Boolean = True
        Public Overrides ReadOnly Property Length As Long
            Get
                Throw New NotSupportedException()
            End Get
        End Property
        Public Overrides Property Position As Long
            Get
                Throw New NotSupportedException()
            End Get
            Set(value As Long)
                Throw New NotSupportedException()
            End Set
        End Property

        Public Overrides Sub Flush()
            _s.Flush()
        End Sub
        Public Overrides Function FlushAsync(ct As CancellationToken) As Task
            Return _s.FlushAsync(ct)
        End Function
        Public Overrides Function Read(buffer() As Byte, offset As Integer, count As Integer) As Integer
            Return _s.Read(buffer, offset, count)
        End Function
        Public Overrides Function ReadAsync(buffer As Memory(Of Byte), Optional ct As CancellationToken = Nothing) As ValueTask(Of Integer)
            Return _s.ReadAsync(buffer, ct)
        End Function
        Public Overrides Function ReadAsync(buffer() As Byte, offset As Integer, count As Integer, ct As CancellationToken) As Task(Of Integer)
            Return _s.ReadAsync(buffer, offset, count, ct)
        End Function
        Public Overrides Sub Write(buffer() As Byte, offset As Integer, count As Integer)
            _s.Write(buffer, offset, count)
        End Sub
        Public Overrides Function WriteAsync(buffer As ReadOnlyMemory(Of Byte), Optional ct As CancellationToken = Nothing) As ValueTask
            Return _s.WriteAsync(buffer, ct)
        End Function
        Public Overrides Function WriteAsync(buffer() As Byte, offset As Integer, count As Integer, ct As CancellationToken) As Task
            Return _s.WriteAsync(buffer, offset, count, ct)
        End Function
        Public Overrides Function Seek(offset As Long, origin As SeekOrigin) As Long
            Throw New NotSupportedException()
        End Function
        Public Overrides Sub SetLength(value As Long)
            Throw New NotSupportedException()
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing AndAlso Interlocked.Exchange(_disposed, 1) = 0 Then
                Try
                    _s.Dispose()
                Catch
                End Try
                Dim c As QuicConnection = _conn, l As QuicListener = _listener
                Task.Run(Async Function()
                             Try
                                 Await c.DisposeAsync()
                             Catch
                             End Try
                             If l IsNot Nothing Then
                                 Try
                                     Await l.DisposeAsync()
                                 Catch
                                 End Try
                             End If
                         End Function)
            End If
            MyBase.Dispose(disposing)
        End Sub
    End Class

End Namespace

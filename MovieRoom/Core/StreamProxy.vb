Option Strict On
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports System.Threading.Channels
Imports System.Threading.Tasks

Namespace MovieRoom

    ''' <summary>
    ''' Stream mode on a guest's PC: a tiny web server on 127.0.0.1 that the player opens like a normal file on the web.
    ''' Each part the player asks for (byte range) is fetched from the host's app over the encrypted room connection.
    ''' Seeking works like with a local file, and the player's own cache reads ahead.
    ''' </summary>
    Public Class StreamProxy
        Implements IDisposable

        Public Const BlockSize As Long = 2L * 1024 * 1024
        Public Const InFlight As Integer = 3

        Private Class Pending
            Public ReadOnly Data As Channel(Of Byte()) = Channel.CreateUnbounded(Of Byte())()
        End Class

        Private ReadOnly _room As GuestRoom
        Private ReadOnly _listener As New TcpListener(IPAddress.Loopback, 0)
        Private ReadOnly _token As String = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant()
        Private ReadOnly _pending As New ConcurrentDictionary(Of Long, Pending)
        Private ReadOnly _cts As New CancellationTokenSource()
        Private _nextReq As Long

        Public Sub New(room As GuestRoom)
            _room = room
        End Sub

        Public ReadOnly Property Port As Integer
            Get
                Return CType(_listener.LocalEndpoint, IPEndPoint).Port
            End Get
        End Property

        Public Function UrlFor(item As PlaylistItem) As String
            Return "http://127.0.0.1:" & Port & "/" & _token & "/" & item.Id & "/movie" & item.Extension()
        End Function

        Public Sub Start()
            _listener.Start()
            Dim ct As CancellationToken = _cts.Token
            Task.Run(Async Function()
                         While Not ct.IsCancellationRequested
                             Try
                                 Dim c As TcpClient = Await _listener.AcceptTcpClientAsync(ct)
                                 Dim unused As Task = Task.Run(Function() ServeAsync(c, ct))
                             Catch ex As OperationCanceledException
                                 Exit While
                             Catch ex As ObjectDisposedException
                                 Exit While
                             Catch ex As Exception
                                 Log.Write("Stream proxy accept failed", ex)
                             End Try
                         End While
                     End Function)
        End Sub

        ' ---------- data from the host ----------

        Friend Sub OnData(reqId As Long, offset As Long, frame As Byte(), start As Integer)
            Dim p As Pending = Nothing
            If _pending.TryGetValue(reqId, p) Then
                Dim part(frame.Length - start - 1) As Byte
                Buffer.BlockCopy(frame, start, part, 0, part.Length)
                p.Data.Writer.TryWrite(part)
            End If
        End Sub

        Friend Sub OnRequestDone(reqId As Long, errorText As String)
            Dim p As Pending = Nothing
            If _pending.TryGetValue(reqId, p) Then
                If errorText Is Nothing Then
                    p.Data.Writer.TryComplete()
                Else
                    p.Data.Writer.TryComplete(New IOException(errorText))
                End If
            End If
        End Sub

        ' ---------- HTTP ----------

        ''' <summary>Parses "bytes=a-b" / "bytes=a-" / "bytes=-n" for a file of size; False when not satisfiable.</summary>
        Public Shared Function ParseRange(header As String, size As Long, ByRef first As Long, ByRef last As Long) As Boolean
            first = 0 : last = size - 1
            If String.IsNullOrWhiteSpace(header) Then Return size > 0
            Dim h As String = header.Trim()
            If Not h.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase) Then Return size > 0
            Dim spec As String = h.Substring(6).Split(","c)(0).Trim()
            Dim dash As Integer = spec.IndexOf("-"c)
            If dash < 0 Then Return False
            Dim a As String = spec.Substring(0, dash).Trim(), b As String = spec.Substring(dash + 1).Trim()
            If a = "" Then
                Dim n As Long
                If Not Long.TryParse(b, n) OrElse n <= 0 Then Return False
                first = Math.Max(0, size - n)
            Else
                If Not Long.TryParse(a, first) Then Return False
                If b <> "" Then
                    Dim l As Long
                    If Not Long.TryParse(b, l) Then Return False
                    last = Math.Min(l, size - 1)
                End If
            End If
            Return first >= 0 AndAlso first < size AndAlso last >= first
        End Function

        Private Shared Function MimeFor(ext As String) As String
            Select Case ext
                Case ".mp4", ".m4v" : Return "video/mp4"
                Case ".mkv" : Return "video/x-matroska"
                Case ".webm" : Return "video/webm"
                Case ".avi" : Return "video/x-msvideo"
                Case Else : Return "application/octet-stream"
            End Select
        End Function

        Private Async Function ServeAsync(client As TcpClient, ct As CancellationToken) As Task
            Dim myRequests As New List(Of Long)
            Try
                client.NoDelay = True
                Using client
                    Dim ns As NetworkStream = client.GetStream()
                    Dim head As String = Await ReadHeadAsync(ns, ct)
                    If head Is Nothing Then Return
                    Dim lines As String() = head.Split({vbCrLf}, StringSplitOptions.None)
                    Dim parts As String() = lines(0).Split(" "c)
                    If parts.Length < 2 Then Return
                    Dim method As String = parts(0).ToUpperInvariant()
                    Dim pathParts As String() = parts(1).Split("/"c, StringSplitOptions.RemoveEmptyEntries)
                    Dim item As PlaylistItem = Nothing
                    Dim id As Integer
                    If pathParts.Length >= 2 AndAlso pathParts(0) = _token AndAlso Integer.TryParse(pathParts(1), id) Then
                        item = _room.State().FindItem(id)
                    End If
                    If item Is Nothing OrElse (method <> "GET" AndAlso method <> "HEAD") Then
                        Await WriteAsciiAsync(ns, "HTTP/1.1 404 Not Found" & vbCrLf & "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf, ct)
                        Return
                    End If
                    Dim rangeHeader As String = Nothing
                    For Each l As String In lines
                        If l.StartsWith("Range:", StringComparison.OrdinalIgnoreCase) Then rangeHeader = l.Substring(6).Trim()
                    Next
                    Dim first As Long, last As Long
                    If Not ParseRange(rangeHeader, item.Size, first, last) Then
                        Await WriteAsciiAsync(ns, "HTTP/1.1 416 Range Not Satisfiable" & vbCrLf & "Content-Range: bytes */" & item.Size & vbCrLf &
                                                  "Content-Length: 0" & vbCrLf & "Connection: close" & vbCrLf & vbCrLf, ct)
                        Return
                    End If
                    Dim length As Long = last - first + 1
                    Dim sb As New StringBuilder()
                    If rangeHeader IsNot Nothing Then
                        sb.Append("HTTP/1.1 206 Partial Content" & vbCrLf)
                        sb.Append("Content-Range: bytes " & first & "-" & last & "/" & item.Size & vbCrLf)
                    Else
                        sb.Append("HTTP/1.1 200 OK" & vbCrLf)
                    End If
                    sb.Append("Content-Type: " & MimeFor(item.Extension()) & vbCrLf)
                    sb.Append("Content-Length: " & length & vbCrLf)
                    sb.Append("Accept-Ranges: bytes" & vbCrLf)
                    sb.Append("Connection: close" & vbCrLf & vbCrLf)
                    Await WriteAsciiAsync(ns, sb.ToString(), ct)
                    If method = "HEAD" Then Return

                    ' keep a few blocks requested ahead of what the player has read
                    Dim queue As New Queue(Of (Id As Long, P As Pending))
                    Dim nextOffset As Long = first
                    Dim endOffset As Long = last + 1
                    While nextOffset < endOffset OrElse queue.Count > 0
                        While queue.Count < InFlight AndAlso nextOffset < endOffset
                            Dim len As Long = Math.Min(BlockSize, endOffset - nextOffset)
                            Dim rid As Long = Interlocked.Increment(_nextReq)
                            Dim p As New Pending()
                            _pending(rid) = p
                            myRequests.Add(rid)
                            _room.RequestRange(rid, item.Id, nextOffset, len)
                            queue.Enqueue((rid, p))
                            nextOffset += len
                        End While
                        Dim cur = queue.Dequeue()
                        Dim reader As ChannelReader(Of Byte()) = cur.P.Data.Reader
                        While True
                            Using t As New CancellationTokenSource(TimeSpan.FromSeconds(45))
                                Using linked = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Token)
                                    If Not Await reader.WaitToReadAsync(linked.Token) Then Exit While
                                End Using
                            End Using
                            Dim chunk As Byte() = Nothing
                            While reader.TryRead(chunk)
                                Await ns.WriteAsync(chunk, ct)
                            End While
                        End While
                        Await reader.Completion        ' throws if the host reported an error
                        Dim removed As Pending = Nothing
                        _pending.TryRemove(cur.Id, removed)
                        myRequests.Remove(cur.Id)
                    End While
                End Using
            Catch ex As OperationCanceledException
            Catch ex As IOException
                ' the player closed the connection (seek or stop): normal
            Catch ex As Exception
                Log.Write("Stream proxy request failed", ex)
            Finally
                For Each rid As Long In myRequests
                    Dim removed As Pending = Nothing
                    If _pending.TryRemove(rid, removed) Then
                        Try
                            _room.CancelRange(rid)
                        Catch
                        End Try
                    End If
                Next
            End Try
        End Function

        Private Shared Async Function ReadHeadAsync(s As NetworkStream, ct As CancellationToken) As Task(Of String)
            Dim buf(8191) As Byte
            Dim got As Integer = 0
            Using t As New CancellationTokenSource(10000)
                Using linked = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Token)
                    While got < buf.Length
                        Dim n As Integer = Await s.ReadAsync(buf.AsMemory(got, buf.Length - got), linked.Token)
                        If n = 0 Then Return Nothing
                        got += n
                        Dim text As String = Encoding.ASCII.GetString(buf, 0, got)
                        Dim i As Integer = text.IndexOf(vbCrLf & vbCrLf, StringComparison.Ordinal)
                        If i >= 0 Then Return text.Substring(0, i)
                    End While
                End Using
            End Using
            Return Nothing
        End Function

        Private Shared Async Function WriteAsciiAsync(s As NetworkStream, text As String, ct As CancellationToken) As Task
            Await s.WriteAsync(Encoding.ASCII.GetBytes(text), ct)
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            _cts.Cancel()
            Try
                _listener.Stop()
            Catch
            End Try
            For Each p In _pending.Values
                p.Data.Writer.TryComplete(New IOException("closed"))
            Next
        End Sub
    End Class

End Namespace

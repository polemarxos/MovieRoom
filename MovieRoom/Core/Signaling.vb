Option Strict On
Imports System.Collections.Generic
Imports System.IO
Imports System.Net.Http
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    ''' <summary>
    ''' Lets the host and a guest swap their addresses once at the start, through a free public message service (ntfy.sh).
    ''' The topic name comes from the room code and every message is encrypted with a key from the room code, so the
    ''' service only ever sees random-looking text. No video, chat or voice goes through it.
    ''' </summary>
    Public Class Signaling
        Implements IDisposable

        Private Shared ReadOnly Http As New HttpClient() With {.Timeout = Timeout.InfiniteTimeSpan}
        Private ReadOnly _server As String
        Private ReadOnly _topic As String
        Private ReadOnly _key As Byte()
        Private ReadOnly _cts As New CancellationTokenSource()

        ''' <summary>A decrypted message for this room (fields "k" = kind, ...).</summary>
        Public Event MessageReceived(msg As JsonObject)

        Public Sub New(server As String, code As String)
            _server = If(String.IsNullOrWhiteSpace(server), "https://ntfy.sh", server.Trim().TrimEnd("/"c))
            _topic = RoomCode.Topic(code)
            _key = RoomCode.SignalKey(code)
        End Sub

        Public Shared Function NowSeconds() As Long
            Return DateTimeOffset.UtcNow.ToUnixTimeSeconds()
        End Function

        Public Async Function PublishAsync(msg As JsonObject, ct As CancellationToken) As Task
            msg("ts") = NowSeconds()
            Dim body As String = RoomCode.Seal(_key, msg.ToJsonString())
            Using cts As CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(ct)
                cts.CancelAfter(TimeSpan.FromSeconds(15))
                Using req As New HttpRequestMessage(HttpMethod.Post, _server & "/" & _topic)
                    req.Content = New StringContent(body, Encoding.UTF8, "text/plain")
                    req.Headers.TryAddWithoutValidation("X-Title", "MovieRoom")
                    Using resp As HttpResponseMessage = Await Http.SendAsync(req, cts.Token)
                        resp.EnsureSuccessStatusCode()
                    End Using
                End Using
            End Using
        End Function

        ''' <summary>Decrypts one line of ntfy's JSON stream; Nothing for other events, other rooms or old messages.</summary>
        Public Function ParseLine(line As String, Optional maxAgeSeconds As Integer = 900) As JsonObject
            Try
                Dim o As JsonObject = TryCast(JsonNode.Parse(line), JsonObject)
                If o Is Nothing OrElse CStr(o("event")) <> "message" Then Return Nothing
                Dim text As String = CStr(o("message"))
                If String.IsNullOrEmpty(text) Then Return Nothing
                Dim plain As String = RoomCode.Open(_key, text)
                If plain Is Nothing Then Return Nothing
                Dim m As JsonObject = TryCast(JsonNode.Parse(plain), JsonObject)
                If m Is Nothing Then Return Nothing
                Dim ts As Long = Json.Int(m, "ts")
                If Math.Abs(NowSeconds() - ts) > maxAgeSeconds Then Return Nothing
                Return m
            Catch
                Return Nothing
            End Try
        End Function

        ''' <summary>Messages already stored for the room (the host's latest offer, for example).</summary>
        Public Async Function PollAsync(sinceSeconds As Integer, ct As CancellationToken) As Task(Of List(Of JsonObject))
            Dim result As New List(Of JsonObject)
            Using cts As CancellationTokenSource = CancellationTokenSource.CreateLinkedTokenSource(ct)
                cts.CancelAfter(TimeSpan.FromSeconds(15))
                Dim text As String = Await Http.GetStringAsync(_server & "/" & _topic & "/json?poll=1&since=" & sinceSeconds & "s", cts.Token)
                For Each line As String In text.Split(ChrW(10))
                    If line.Trim() = "" Then Continue For
                    Dim m As JsonObject = ParseLine(line)
                    If m IsNot Nothing Then result.Add(m)
                Next
            End Using
            Return result
        End Function

        ''' <summary>Listens for new messages until Dispose (reconnects by itself).</summary>
        Public Sub StartListening()
            Task.Run(AddressOf ListenLoopAsync)
        End Sub

        Private Async Function ListenLoopAsync() As Task
            Dim ct As CancellationToken = _cts.Token
            Dim since As String = "10s"
            While Not ct.IsCancellationRequested
                Try
                    Using req As New HttpRequestMessage(HttpMethod.Get, _server & "/" & _topic & "/json?since=" & since)
                        Using resp As HttpResponseMessage = Await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct)
                            resp.EnsureSuccessStatusCode()
                            Using s As Stream = Await resp.Content.ReadAsStreamAsync(ct)
                                Using rd As New StreamReader(s, Encoding.UTF8)
                                    While Not ct.IsCancellationRequested
                                        Dim line As String = Await rd.ReadLineAsync(ct)
                                        If line Is Nothing Then Exit While
                                        Dim raw As JsonObject = Nothing
                                        Try
                                            raw = TryCast(JsonNode.Parse(line), JsonObject)
                                        Catch
                                        End Try
                                        If raw IsNot Nothing AndAlso raw("id") IsNot Nothing Then since = CStr(raw("id"))
                                        Dim m As JsonObject = ParseLine(line)
                                        If m IsNot Nothing Then RaiseEvent MessageReceived(m)
                                    End While
                                End Using
                            End Using
                        End Using
                    End Using
                Catch ex As OperationCanceledException When ct.IsCancellationRequested
                    Exit While
                Catch ex As Exception
                    Log.Write("Signalling connection dropped", ex)
                End Try
                Try
                    Await Task.Delay(2000, ct)
                Catch
                    Exit While
                End Try
            End While
        End Function

        Public Sub Dispose() Implements IDisposable.Dispose
            _cts.Cancel()
        End Sub
    End Class

End Namespace

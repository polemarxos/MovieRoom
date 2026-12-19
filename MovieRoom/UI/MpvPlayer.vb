Option Strict On
Imports System.Collections.Concurrent
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Globalization
Imports System.IO
Imports System.IO.Pipes
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    ''' <summary>
    ''' mpv (tools\mpv\mpv.exe) drawing inside a panel of the window (--wid), controlled through its JSON IPC pipe.
    ''' mpv's own keys and mouse buttons are switched off; the ones MovieRoom needs come back as "script-message"s.
    ''' Events are raised on a background thread.
    ''' </summary>
    Public Class MpvPlayer
        Implements IDisposable

        Private _proc As Process
        Private _pipe As NamedPipeClientStream
        Private ReadOnly _writeLock As New SemaphoreSlim(1, 1)
        Private ReadOnly _pending As New ConcurrentDictionary(Of Integer, TaskCompletionSource(Of JsonObject))
        Private _nextRequest As Integer
        Private _disposed As Boolean
        Private _job As IntPtr

        Public Event ClientMessage(args As String())
        Public Event FileLoaded()
        Public Event EndOfFile(reason As String)
        Public Event PropertyChanged(name As String)
        Public Event Exited()

        ' latest values (updated from mpv's property-change events)
        Public ReadOnly Property TimePos As Double = Double.NaN
        Public ReadOnly Property Duration As Double = 0
        Public ReadOnly Property Paused As Boolean = True
        Public ReadOnly Property PausedForCache As Boolean
        Public ReadOnly Property Seeking As Boolean
        Public ReadOnly Property CacheEnd As Double
        Public ReadOnly Property EofReached As Boolean
        Public ReadOnly Property Idle As Boolean = True
        Public ReadOnly Property Speed As Double = 1.0
        Public ReadOnly Property TrackList As JsonArray
        ''' <summary>Local clock (ms) when TimePos was last reported.</summary>
        Public ReadOnly Property TimePosAtMs As Long

        Public ReadOnly Property IsRunning As Boolean
            Get
                Return _proc IsNot Nothing AndAlso Not _proc.HasExited AndAlso _pipe IsNot Nothing AndAlso _pipe.IsConnected
            End Get
        End Property

        ''' <summary>Where the player is now, guessed between mpv's updates.</summary>
        Public Function CurrentPosition() As Double
            Dim t As Double = TimePos
            If Double.IsNaN(t) Then Return 0
            If Not Paused AndAlso Not PausedForCache AndAlso Not Seeking Then
                t += (Room.LocalMs() - TimePosAtMs) / 1000.0 * Speed
            End If
            Return t
        End Function

        Private Shared Function InputConf() As String
            Dim lines As String() = {
                "MBTN_LEFT script-message mr click",
                "MBTN_LEFT_DBL script-message mr dblclick",
                "MBTN_RIGHT script-message mr rclick",
                "WHEEL_UP script-message mr wheel up",
                "WHEEL_DOWN script-message mr wheel down",
                "SPACE script-message mr key space",
                "ENTER script-message mr key enter",
                "f script-message mr key f",
                "ESC script-message mr key esc",
                "LEFT script-message mr key left",
                "RIGHT script-message mr key right",
                "UP script-message mr key up",
                "DOWN script-message mr key down",
                "m script-message mr key m"}
            Dim f As String = Path.Combine(AppPaths.DataFolder(), "mpv-input.conf")
            File.WriteAllLines(f, lines)
            Return f
        End Function

        Public Async Function StartAsync(windowHandle As IntPtr, volume As Integer) As Task
            Dim exe As String = ToolsManager.MpvExe()
            If Not File.Exists(exe) Then Throw New FileNotFoundException("mpv is not installed.", exe)
            Dim pipeName As String = "movieroom-" & Environment.ProcessId & "-" & Guid.NewGuid().ToString("N").Substring(0, 8)
            Dim psi As New ProcessStartInfo(exe) With {.UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = Path.GetDirectoryName(exe)}
            Dim args As String() = {
                "--wid=" & windowHandle.ToInt64().ToString(CultureInfo.InvariantCulture),
                "--input-ipc-server=\\.\pipe\" & pipeName,
                "--config=no", "--load-scripts=no", "--ytdl=no", "--osc=no", "--no-terminal",
                "--idle=yes", "--force-window=yes", "--keep-open=yes",
                "--no-input-default-bindings", "--input-conf=" & InputConf(), "--input-vo-keyboard=yes",
                "--osd-level=1", "--osd-bar=no", "--osd-font=Segoe UI", "--osd-font-size=36",
                "--cursor-autohide=1500",
                "--hwdec=auto-safe",
                "--cache=yes", "--demuxer-max-bytes=400MiB", "--demuxer-max-back-bytes=150MiB", "--cache-secs=300",
                "--network-timeout=60",
                "--sub-auto=no", "--sub-font=Segoe UI",
                "--volume=" & volume, "--volume-max=130",
                "--msg-level=all=warn", "--log-file=" & Path.Combine(AppPaths.DataFolder(), "mpv-log.txt")}
            For Each a As String In args
                psi.ArgumentList.Add(a)
            Next
            ' the movie stream is on 127.0.0.1: never send it through a proxy the PC may have set for programs
            For Each v As String In {"http_proxy", "HTTP_PROXY", "https_proxy", "HTTPS_PROXY", "all_proxy", "ALL_PROXY"}
                psi.Environment.Remove(v)
            Next
            _proc = Process.Start(psi)
            _proc.EnableRaisingEvents = True
            AddHandler _proc.Exited, Sub(s, e) If Not _disposed Then RaiseEvent Exited()
            AddToKillJob(_proc)

            _pipe = New NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous)
            Dim until As DateTime = DateTime.UtcNow.AddSeconds(10)
            While True
                Try
                    Await _pipe.ConnectAsync(500)
                    Exit While
                Catch ex As TimeoutException
                    If _proc.HasExited Then Throw New IOException("mpv stopped right after starting (exit code " & _proc.ExitCode & ").")
                    If DateTime.UtcNow > until Then Throw New IOException("mpv did not open its control pipe.")
                End Try
            End While
            Dim unused As Task = Task.Run(AddressOf ReadLoopAsync)
            Dim id As Integer = 1
            For Each p As String In {"time-pos", "duration", "pause", "paused-for-cache", "seeking", "demuxer-cache-time", "eof-reached", "idle-active", "speed", "track-list"}
                Send(New JsonArray("observe_property", id, p))
                id += 1
            Next
        End Function

        ' ---------- sending ----------

        Private Sub Send(cmd As JsonArray, Optional requestId As Integer = 0)
            If _pipe Is Nothing OrElse Not _pipe.IsConnected Then Return
            Dim o As New JsonObject()
            o("command") = cmd
            If requestId > 0 Then o("request_id") = requestId
            Dim bytes As Byte() = Encoding.UTF8.GetBytes(o.ToJsonString() & vbLf)
            Task.Run(Async Function()
                         Await _writeLock.WaitAsync()
                         Try
                             Await _pipe.WriteAsync(bytes)
                             Await _pipe.FlushAsync()
                         Catch ex As Exception
                             Log.Write("mpv command failed", ex)
                         Finally
                             _writeLock.Release()
                         End Try
                     End Function)
        End Sub

        Public Sub Command(ParamArray parts As Object())
            Dim a As New JsonArray()
            For Each p As Object In parts
                If TypeOf p Is Boolean Then
                    a.Add(CBool(p))
                ElseIf TypeOf p Is Integer OrElse TypeOf p Is Long Then
                    a.Add(Convert.ToInt64(p))
                ElseIf TypeOf p Is Double OrElse TypeOf p Is Single Then
                    a.Add(Convert.ToDouble(p))
                Else
                    a.Add(Convert.ToString(p, CultureInfo.InvariantCulture))
                End If
            Next
            Send(a)
        End Sub

        Public Async Function GetPropertyAsync(name As String) As Task(Of JsonNode)
            Dim id As Integer = Interlocked.Increment(_nextRequest) + 1000
            Dim tcs As New TaskCompletionSource(Of JsonObject)(TaskCreationOptions.RunContinuationsAsynchronously)
            _pending(id) = tcs
            Send(New JsonArray("get_property", name), id)
            Dim done As Task = Await Task.WhenAny(tcs.Task, Task.Delay(3000))
            Dim removed As TaskCompletionSource(Of JsonObject) = Nothing
            _pending.TryRemove(id, removed)
            If done IsNot tcs.Task Then Return Nothing
            Return tcs.Task.Result("data")
        End Function

        Public Sub LoadFile(url As String)
            _TimePos = Double.NaN
            _Duration = 0
            _EofReached = False
            Command("loadfile", url, "replace")
        End Sub

        Public Sub StopPlayback()
            Command("stop")
        End Sub

        Public Sub SetPause(p As Boolean)
            _Paused = p
            Command("set_property", "pause", p)
        End Sub

        Public Sub Seek(seconds As Double)
            _TimePos = seconds
            _TimePosAtMs = Room.LocalMs()
            Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "absolute")
        End Sub

        Public Sub SetSpeed(s As Double)
            If Math.Abs(s - Speed) < 0.001 Then Return
            _Speed = s
            Command("set_property", "speed", s)
        End Sub

        Public Sub SetVolume(v As Integer)
            Command("set_property", "volume", v)
        End Sub

        Public Sub SetMute(m As Boolean)
            Command("set_property", "mute", m)
        End Sub

        Public Sub SetProperty(name As String, value As Object)
            Command("set_property", name, value)
        End Sub

        Public Sub ShowText(text As String, Optional ms As Integer = 2500)
            Command("show-text", text, ms)
        End Sub

        Public Sub AddSubtitleFile(path As String, title As String)
            Command("sub-add", path, "select", title)
        End Sub

        Public Sub RemoveExternalSubtitles()
            Dim tl As JsonArray = TrackList
            If tl Is Nothing Then Return
            For Each n As JsonNode In tl
                Dim t As JsonObject = TryCast(n, JsonObject)
                If t Is Nothing Then Continue For
                If Json.Str(t, "type") = "sub" AndAlso Json.Bool(t, "external") Then Command("sub-remove", Json.Int(t, "id"))
            Next
        End Sub

        Public Sub SelectSubtitle(id As Integer)
            If id <= 0 Then
                Command("set_property", "sid", "no")
            Else
                Command("set_property", "sid", id)
            End If
        End Sub

        ''' <summary>Subtitle tracks inside the file: (id, label).</summary>
        Public Function SubtitleTracks() As List(Of (Id As Integer, Label As String))
            Dim list As New List(Of (Id As Integer, Label As String))
            Dim tl As JsonArray = TrackList
            If tl Is Nothing Then Return list
            For Each n As JsonNode In tl
                Dim t As JsonObject = TryCast(n, JsonObject)
                If t Is Nothing OrElse Json.Str(t, "type") <> "sub" OrElse Json.Bool(t, "external") Then Continue For
                Dim parts As New List(Of String)
                Dim lang As String = Json.Str(t, "lang"), title As String = Json.Str(t, "title"), codec As String = Json.Str(t, "codec")
                If lang <> "" Then parts.Add(lang.ToUpperInvariant())
                If title <> "" Then parts.Add(title)
                If codec <> "" Then parts.Add("(" & codec & ")")
                If Json.Bool(t, "forced") Then parts.Add("forced")
                list.Add((CInt(Json.Int(t, "id")), "Track " & Json.Int(t, "id") & ": " & If(parts.Count = 0, "unnamed", String.Join(" ", parts))))
            Next
            Return list
        End Function

        ' ---------- receiving ----------

        Private Async Function ReadLoopAsync() As Task
            Try
                Using rd As New StreamReader(_pipe, New UTF8Encoding(False), False, 8192, leaveOpen:=True)
                    While Not _disposed
                        Dim line As String = Await rd.ReadLineAsync()
                        If line Is Nothing Then Exit While
                        Dim o As JsonObject = Nothing
                        Try
                            o = TryCast(JsonNode.Parse(line), JsonObject)
                        Catch
                        End Try
                        If o IsNot Nothing Then Handle(o)
                    End While
                End Using
            Catch ex As Exception
                If Not _disposed Then Log.Write("mpv pipe closed", ex)
            End Try
        End Function

        Private Sub Handle(o As JsonObject)
            Dim ev As String = Json.Str(o, "event", Nothing)
            If ev Is Nothing Then
                Dim id As Integer = CInt(Json.Int(o, "request_id"))
                Dim tcs As TaskCompletionSource(Of JsonObject) = Nothing
                If id > 0 AndAlso _pending.TryGetValue(id, tcs) Then tcs.TrySetResult(o)
                Return
            End If
            Select Case ev
                Case "property-change"
                    Dim name As String = Json.Str(o, "name")
                    Dim hasData As Boolean = o.ContainsKey("data") AndAlso o("data") IsNot Nothing
                    Select Case name
                        Case "time-pos"
                            _TimePos = If(hasData, Json.Num(o, "data"), Double.NaN)
                            _TimePosAtMs = Room.LocalMs()
                        Case "duration" : _Duration = If(hasData, Json.Num(o, "data"), 0)
                        Case "pause" : _Paused = Json.Bool(o, "data", True)
                        Case "paused-for-cache" : _PausedForCache = Json.Bool(o, "data")
                        Case "seeking" : _Seeking = Json.Bool(o, "data")
                        Case "demuxer-cache-time" : _CacheEnd = If(hasData, Json.Num(o, "data"), 0)
                        Case "eof-reached" : _EofReached = Json.Bool(o, "data")
                        Case "idle-active" : _Idle = Json.Bool(o, "data", True)
                        Case "speed" : _Speed = If(hasData, Json.Num(o, "data", 1), 1)
                        Case "track-list" : _TrackList = TryCast(o("data")?.DeepClone(), JsonArray)
                    End Select
                    RaiseEvent PropertyChanged(name)
                Case "client-message"
                    Dim a As JsonArray = TryCast(o("args"), JsonArray)
                    If a Is Nothing Then Return
                    Dim parts(a.Count - 1) As String
                    For i As Integer = 0 To a.Count - 1
                        parts(i) = If(a(i) Is Nothing, "", a(i).GetValue(Of String)())
                    Next
                    RaiseEvent ClientMessage(parts)
                Case "file-loaded"
                    RaiseEvent FileLoaded()
                Case "end-file"
                    RaiseEvent EndOfFile(Json.Str(o, "reason"))
            End Select
        End Sub

        ' ---------- cleanup: mpv must never outlive MovieRoom ----------

        <StructLayout(LayoutKind.Sequential)>
        Private Structure JOBOBJECT_BASIC_LIMIT_INFORMATION
            Public PerProcessUserTimeLimit As Long
            Public PerJobUserTimeLimit As Long
            Public LimitFlags As UInteger
            Public MinimumWorkingSetSize As UIntPtr
            Public MaximumWorkingSetSize As UIntPtr
            Public ActiveProcessLimit As UInteger
            Public Affinity As UIntPtr
            Public PriorityClass As UInteger
            Public SchedulingClass As UInteger
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure IO_COUNTERS
            Public A As ULong, B As ULong, C As ULong, D As ULong, E As ULong, F As ULong
        End Structure

        <StructLayout(LayoutKind.Sequential)>
        Private Structure JOBOBJECT_EXTENDED_LIMIT_INFORMATION
            Public BasicLimitInformation As JOBOBJECT_BASIC_LIMIT_INFORMATION
            Public IoInfo As IO_COUNTERS
            Public ProcessMemoryLimit As UIntPtr
            Public JobMemoryLimit As UIntPtr
            Public PeakProcessMemoryUsed As UIntPtr
            Public PeakJobMemoryUsed As UIntPtr
        End Structure

        <DllImport("kernel32.dll", CharSet:=CharSet.Unicode)>
        Private Shared Function CreateJobObject(attrs As IntPtr, name As String) As IntPtr
        End Function
        <DllImport("kernel32.dll")>
        Private Shared Function SetInformationJobObject(job As IntPtr, infoClass As Integer, ByRef info As JOBOBJECT_EXTENDED_LIMIT_INFORMATION, size As Integer) As Boolean
        End Function
        <DllImport("kernel32.dll")>
        Private Shared Function AssignProcessToJobObject(job As IntPtr, process As IntPtr) As Boolean
        End Function

        Private Sub AddToKillJob(p As Process)
            Try
                _job = CreateJobObject(IntPtr.Zero, Nothing)
                Dim info As New JOBOBJECT_EXTENDED_LIMIT_INFORMATION()
                info.BasicLimitInformation.LimitFlags = &H2000UI       ' JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                SetInformationJobObject(_job, 9, info, Marshal.SizeOf(info))
                AssignProcessToJobObject(_job, p.Handle)
            Catch ex As Exception
                Log.Write("Job object failed", ex)
            End Try
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            If _disposed Then Return
            _disposed = True
            Try
                ' ask politely first (written straight away, not queued), then make sure it is gone
                Dim q As Byte() = Encoding.UTF8.GetBytes("{""command"":[""quit""]}" & vbLf)
                If _pipe IsNot Nothing AndAlso _pipe.IsConnected Then _pipe.Write(q, 0, q.Length) : _pipe.Flush()
            Catch
            End Try
            Try
                If _proc IsNot Nothing AndAlso Not _proc.WaitForExit(1500) Then _proc.Kill()
            Catch
            End Try
            Try
                _pipe?.Dispose()
            Catch
            End Try
        End Sub
    End Class

End Namespace

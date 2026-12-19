Option Strict On
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    ''' <summary>
    ''' Downloads the tools MovieRoom needs into the "tools" folder next to the app: the mpv player (from the
    ''' shinchiro or zhongfly Windows builds on GitHub) and 7zr.exe (official 7-Zip, to unpack mpv's .7z archive).
    ''' Every download is checked against the SHA-256 GitHub publishes for the release file when there is one.
    ''' </summary>
    Public Class ToolsManager

        Public Shared ReadOnly MpvRepos As String() = {"shinchiro/mpv-winbuild-cmake", "zhongfly/mpv-winbuild"}
        Public Const SevenZipRepo As String = "ip7z/7zip"
        Public Shared ReadOnly MpvAssetPattern As New Regex("^mpv-x86_64-\d{8}-git-[0-9a-f]+\.7z$", RegexOptions.IgnoreCase)

        Private Shared ReadOnly Http As HttpClient = CreateClient()

        Private Shared Function CreateClient() As HttpClient
            Dim c As New HttpClient() With {.Timeout = TimeSpan.FromMinutes(15)}
            c.DefaultRequestHeaders.UserAgent.ParseAdd("MovieRoom/" & GetType(ToolsManager).Assembly.GetName().Version.ToString(3))
            Return c
        End Function

        Public Shared Function MpvExe() As String
            Return Path.Combine(AppPaths.ToolsFolder(), "mpv", "mpv.exe")
        End Function

        Public Shared Function SevenZipExe() As String
            Return Path.Combine(AppPaths.ToolsFolder(), "7zr.exe")
        End Function

        Public Shared Function HasMpv() As Boolean
            Return File.Exists(MpvExe())
        End Function

        Private Shared Function VersionsFile() As String
            Return Path.Combine(AppPaths.ToolsFolder(), "versions.json")
        End Function

        ''' <summary>Which mpv build is installed ("" if unknown).</summary>
        Public Shared Function InstalledMpvBuild() As String
            Try
                If File.Exists(VersionsFile()) Then
                    Using doc = JsonDocument.Parse(File.ReadAllText(VersionsFile()))
                        Dim v As JsonElement
                        If doc.RootElement.TryGetProperty("mpv", v) Then Return v.GetString()
                    End Using
                End If
            Catch
            End Try
            Return ""
        End Function

        ''' <summary>True when the tools folder can be written (the app is not in a protected folder).</summary>
        Public Shared Function CanWriteTools() As Boolean
            Try
                Directory.CreateDirectory(AppPaths.ToolsFolder())
                Dim probe As String = Path.Combine(AppPaths.ToolsFolder(), ".write-test")
                File.WriteAllText(probe, "ok")
                File.Delete(probe)
                Return True
            Catch
                Return False
            End Try
        End Function

        Public Class Asset
            Public Name As String = ""
            Public Url As String = ""
            Public Sha256 As String = ""
            Public Tag As String = ""
        End Class

        ''' <summary>The newest release asset whose name matches, through the API, or the release web page if the API is rate limited.</summary>
        Public Shared Async Function FindAssetAsync(repo As String, matches As Func(Of String, Boolean), ct As CancellationToken) As Task(Of Asset)
            Try
                Using req As New HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" & repo & "/releases/latest")
                    req.Headers.Accept.ParseAdd("application/vnd.github+json")
                    Using resp As HttpResponseMessage = Await Http.SendAsync(req, ct)
                        If resp.IsSuccessStatusCode Then
                            Using doc = JsonDocument.Parse(Await resp.Content.ReadAsStringAsync(ct))
                                Dim tag As String = doc.RootElement.GetProperty("tag_name").GetString()
                                For Each a As JsonElement In doc.RootElement.GetProperty("assets").EnumerateArray()
                                    Dim name As String = a.GetProperty("name").GetString()
                                    If Not matches(name) Then Continue For
                                    Dim sha As String = ""
                                    Dim d As JsonElement
                                    If a.TryGetProperty("digest", d) AndAlso d.ValueKind = JsonValueKind.String AndAlso d.GetString().StartsWith("sha256:") Then
                                        sha = d.GetString().Substring(7).ToLowerInvariant()
                                    End If
                                    Return New Asset With {.Name = name, .Url = a.GetProperty("browser_download_url").GetString(), .Sha256 = sha, .Tag = tag}
                                Next
                                Return Nothing
                            End Using
                        End If
                        Log.Write("GitHub API answered " & CInt(resp.StatusCode) & " for " & repo & ", trying the release page")
                    End Using
                End Using
            Catch ex As OperationCanceledException When ct.IsCancellationRequested
                Throw
            Catch ex As Exception
                Log.Write("GitHub API failed for " & repo, ex)
            End Try
            Return Await FindAssetFromWebAsync(repo, matches, ct)
        End Function

        Private Shared Async Function FindAssetFromWebAsync(repo As String, matches As Func(Of String, Boolean), ct As CancellationToken) As Task(Of Asset)
            Using h As New HttpClientHandler() With {.AllowAutoRedirect = False}
                Using c As New HttpClient(h) With {.Timeout = TimeSpan.FromSeconds(30)}
                    c.DefaultRequestHeaders.UserAgent.ParseAdd("MovieRoom")
                    Using resp As HttpResponseMessage = Await c.GetAsync("https://github.com/" & repo & "/releases/latest", ct)
                        Dim loc As Uri = resp.Headers.Location
                        If loc Is Nothing Then Return Nothing
                        Dim i As Integer = loc.AbsolutePath.LastIndexOf("/tag/", StringComparison.Ordinal)
                        If i < 0 Then Return Nothing
                        Dim tag As String = Uri.UnescapeDataString(loc.AbsolutePath.Substring(i + 5))
                        Dim html As String = Await Http.GetStringAsync("https://github.com/" & repo & "/releases/expanded_assets/" & Uri.EscapeDataString(tag), ct)
                        For Each m As Match In Regex.Matches(html, "href=""(/" & Regex.Escape(repo) & "/releases/download/[^""]+)""")
                            Dim url As String = m.Groups(1).Value
                            Dim name As String = Uri.UnescapeDataString(url.Substring(url.LastIndexOf("/"c) + 1))
                            If matches(name) Then Return New Asset With {.Name = name, .Url = "https://github.com" & url, .Tag = tag}
                        Next
                    End Using
                End Using
            End Using
            Return Nothing
        End Function

        Public Shared Function IsAllowedUrl(url As String) As Boolean
            Dim u As Uri = Nothing
            If Not Uri.TryCreate(url, UriKind.Absolute, u) OrElse u.Scheme <> Uri.UriSchemeHttps Then Return False
            Return u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        End Function

        ''' <summary>Downloads to dest; checks the SHA-256 when known. progress: 0..100 (or -1 when the size is unknown).</summary>
        Public Shared Async Function DownloadAsync(a As Asset, dest As String, progress As Action(Of Integer), ct As CancellationToken) As Task
            If Not IsAllowedUrl(a.Url) Then Throw New InvalidOperationException("Refusing to download from " & a.Url)
            Dim tmp As String = dest & ".part"
            Using resp As HttpResponseMessage = Await Http.GetAsync(a.Url, HttpCompletionOption.ResponseHeadersRead, ct)
                resp.EnsureSuccessStatusCode()
                Dim total As Long = If(resp.Content.Headers.ContentLength, -1L)
                Using src As Stream = Await resp.Content.ReadAsStreamAsync(ct)
                    Using fs As New FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)
                        Dim buf(81919) As Byte
                        Dim done As Long = 0
                        Dim lastPct As Integer = -2
                        While True
                            Dim n As Integer = Await src.ReadAsync(buf, ct)
                            If n <= 0 Then Exit While
                            Await fs.WriteAsync(buf.AsMemory(0, n), ct)
                            done += n
                            Dim pct As Integer = If(total > 0, CInt(done * 100 \ total), -1)
                            If pct <> lastPct Then progress?.Invoke(pct) : lastPct = pct
                        End While
                    End Using
                End Using
            End Using
            If a.Sha256 <> "" Then
                Dim actual As String
                Using fs As New FileStream(tmp, FileMode.Open, FileAccess.Read)
                    actual = Convert.ToHexString(Await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant()
                End Using
                If actual <> a.Sha256 Then
                    File.Delete(tmp)
                    Throw New InvalidDataException(a.Name & " does not match the checksum GitHub published for it. It was deleted.")
                End If
            End If
            File.Move(tmp, dest, overwrite:=True)
        End Function

        ''' <summary>Downloads (or updates) mpv. status gets short texts for the progress window.</summary>
        Public Shared Async Function InstallMpvAsync(status As Action(Of String, Integer), ct As CancellationToken) As Task
            If Not CanWriteTools() Then
                Throw New UnauthorizedAccessException("MovieRoom can't write to " & AppPaths.ToolsFolder() & ". Move MovieRoom to a folder you can write to (for example Documents or the Desktop).")
            End If
            Dim tools As String = AppPaths.ToolsFolder()

            If Not File.Exists(SevenZipExe()) Then
                status?.Invoke("Finding 7-Zip...", -1)
                Dim z As Asset = Await FindAssetAsync(SevenZipRepo, Function(n) n.Equals("7zr.exe", StringComparison.OrdinalIgnoreCase), ct)
                If z Is Nothing Then Throw New IOException("7zr.exe was not found in the latest 7-Zip release on GitHub.")
                Await DownloadAsync(z, SevenZipExe(), Sub(p) status?.Invoke("Downloading 7-Zip...", p), ct)
            End If

            Dim mpv As Asset = Nothing
            For Each repo As String In MpvRepos
                status?.Invoke("Finding the newest mpv player...", -1)
                mpv = Await FindAssetAsync(repo, Function(n) MpvAssetPattern.IsMatch(n), ct)
                If mpv IsNot Nothing Then Exit For
            Next
            If mpv Is Nothing Then Throw New IOException("No Windows build of mpv was found on GitHub.")

            Dim archive As String = Path.Combine(tools, mpv.Name)
            Await DownloadAsync(mpv, archive, Sub(p) status?.Invoke("Downloading mpv (" & mpv.Name & ")...", p), ct)

            status?.Invoke("Unpacking mpv...", -1)
            Dim target As String = Path.Combine(tools, "mpv")
            Dim staging As String = Path.Combine(tools, "mpv.new")
            If Directory.Exists(staging) Then Directory.Delete(staging, True)
            Directory.CreateDirectory(staging)
            Dim psi As New ProcessStartInfo(SevenZipExe()) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True}
            psi.ArgumentList.Add("x")
            psi.ArgumentList.Add(archive)
            psi.ArgumentList.Add("-o" & staging)
            psi.ArgumentList.Add("-y")
            Using p As Process = Process.Start(psi)
                Dim outTask As Task(Of String) = p.StandardOutput.ReadToEndAsync(ct)
                Dim errTask As Task(Of String) = p.StandardError.ReadToEndAsync(ct)
                Await p.WaitForExitAsync(ct)
                If p.ExitCode <> 0 Then Throw New IOException("Unpacking mpv failed: " & (Await errTask).Trim())
            End Using
            Dim exe As String = Path.Combine(staging, "mpv.exe")
            If Not File.Exists(exe) Then
                ' some archives have a folder inside
                For Each f As String In Directory.GetFiles(staging, "mpv.exe", SearchOption.AllDirectories)
                    exe = f
                Next
            End If
            If Not File.Exists(exe) Then Throw New IOException("mpv.exe was not in the downloaded archive.")
            Dim exeDir As String = Path.GetDirectoryName(exe)
            If Directory.Exists(target) Then Directory.Delete(target, True)
            Directory.Move(exeDir, target)
            If Directory.Exists(staging) Then Directory.Delete(staging, True)
            Try
                File.Delete(archive)
            Catch
            End Try
            File.WriteAllText(VersionsFile(), JsonSerializer.Serialize(New Dictionary(Of String, String) From {{"mpv", mpv.Name}, {"mpvTag", mpv.Tag}}))
            status?.Invoke("mpv is ready.", 100)
        End Function
    End Class

End Namespace

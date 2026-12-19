Option Strict On
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Imaging
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace MovieRoom

    Public Module Program

        <STAThread>
        Public Sub Main(args As String())
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2)
            Application.EnableVisualStyles()
            Application.SetCompatibleTextRenderingDefault(False)
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException)
            AddHandler Application.ThreadException, AddressOf OnThreadException
            AddHandler AppDomain.CurrentDomain.UnhandledException, Sub(s, e) Log.Write("Unhandled", TryCast(e.ExceptionObject, Exception))
            AddHandler TaskScheduler.UnobservedTaskException, Sub(s, e)
                                                                  Log.Write("Unobserved task error", e.Exception)
                                                                  e.SetObserved()
                                                              End Sub

            Dim shotIndex As Integer = Array.IndexOf(args, "--screenshots")
            If shotIndex >= 0 AndAlso shotIndex + 1 < args.Length Then
                ' no message boxes in the GUI check: an error ends the run with exit code 3
                RemoveHandler Application.ThreadException, AddressOf OnThreadException
                AddHandler Application.ThreadException, Sub(s, e)
                                                            Log.Write("Screenshot run failed: " & e.Exception.ToString())
                                                            Environment.Exit(3)
                                                        End Sub
                Screenshots.Run(args(shotIndex + 1))
                Return
            End If

            Log.Write("MovieRoom " & Updater.CurrentVersion().ToString(3) & " started")
            ' start screen -> room -> start screen ... until the start screen is closed without opening a room
            While True
                Dim start As New StartForm()
                Application.Run(start)
                Dim room As Room = start.OpenedRoom
                start.Dispose()
                If room Is Nothing Then Exit While
                Using f As New RoomForm(room)
                    Application.Run(f)
                End Using
            End While
        End Sub

        Private Sub OnThreadException(sender As Object, e As System.Threading.ThreadExceptionEventArgs)
            ShowCrash(e.Exception)
        End Sub

        Private _crashShown As Boolean
        Private Sub ShowCrash(ex As Exception)
            Log.Write("Error", ex)
            If _crashShown Then Return
            _crashShown = True
            Try
                MessageBox.Show("Something went wrong: " & ex.Message & Environment.NewLine & Environment.NewLine &
                                "Details are in " & Path.Combine(AppPaths.DataFolder(), "log.txt"), "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Error)
            Finally
                _crashShown = False
            End Try
        End Sub
    End Module

    ''' <summary>
    ''' GUI check: "MovieRoom.exe --screenshots folder" opens every window with sample content, saves a PNG of each and
    ''' exits. Used by the CI build, so the screens can be looked at before a release.
    ''' </summary>
    Public Module Screenshots

        <DllImport("user32.dll")>
        Private Function PrintWindow(hwnd As IntPtr, hdc As IntPtr, flags As UInteger) As Boolean
        End Function

        Private Sub Pump(ms As Integer)
            Dim until As DateTime = DateTime.UtcNow.AddMilliseconds(ms)
            While DateTime.UtcNow < until
                Application.DoEvents()
                Thread.Sleep(15)
            End While
        End Sub

        Private Function Capture(f As Form) As Bitmap
            Dim bmp As New Bitmap(f.Width, f.Height, PixelFormat.Format32bppArgb)
            Using g As Graphics = Graphics.FromImage(bmp)
                Dim hdc As IntPtr = g.GetHdc()
                Dim ok As Boolean
                Try
                    ok = PrintWindow(f.Handle, hdc, 2)        ' PW_RENDERFULLCONTENT
                Finally
                    g.ReleaseHdc(hdc)
                End Try
                If Not ok Then f.DrawToBitmap(bmp, New Rectangle(Point.Empty, f.Size))
            End Using
            Return bmp
        End Function

        Private Sub Save(f As Form, folder As String, name As String, Optional extra As Action(Of Bitmap) = Nothing)
            f.StartPosition = FormStartPosition.Manual
            f.Location = New Point(0, 0)
            f.Show()
            Pump(900)
            Using bmp As Bitmap = Capture(f)
                extra?.Invoke(bmp)
                bmp.Save(Path.Combine(folder, name & ".png"), ImageFormat.Png)
            End Using
            Log.Write("Screenshot saved: " & name)
        End Sub

        Public Sub Run(folder As String)
            Directory.CreateDirectory(folder)
            Dim s As AppSettings = AppSettings.Current
            If s.Name = "" Then s.Name = "Polemarxos"

            Using f As New StartForm()
                Save(f, folder, "01-start")
            End Using
            Using f As New HostDialog()
                Save(f, folder, "02-host-dialog")
            End Using
            Using f As New JoinDialog() With {.DemoMode = True}
                Save(f, folder, "03-join-dialog")
            End Using
            Using f As New ToolsDialog() With {.StartDownload = False}
                Save(f, folder, "04-tools-dialog")
            End Using
            Using f As New SettingsDialog()
                Save(f, folder, "05-settings")
            End Using
            Using f As New ServersDialog({New SignalServerEntry With {.Name = AppSettings.DefaultServerName, .Url = AppSettings.DefaultServer},
                                          New SignalServerEntry With {.Name = "My Oracle server", .Url = "http://203.0.113.10:8085"}}, "http://203.0.113.10:8085")
                Save(f, folder, "13-servers")
            End Using
            Using f As New SubtitleStyleDialog(New SubtitleStyle())
                Save(f, folder, "06-subtitle-style")
            End Using

            ' a real room on this PC with two guests
            Dim tmp As String = Path.Combine(Path.GetTempPath(), "movieroom-shots")
            Directory.CreateDirectory(tmp)
            Dim files As New List(Of String)
            For Each n As String In {"The Grand Adventure (2024).mkv", "Night at the Lighthouse.mp4", "Episode 3 - The Storm.mkv"}
                Dim p As String = Path.Combine(tmp, n)
                File.WriteAllBytes(p, New Byte(2 * 1024 * 1024) {})
                files.Add(p)
            Next
            Dim host As New HostRoom(s.Name, New HostOptions With {.LocalOnly = True, .Port = 0})
            Task.Run(Function() host.StartAsync()).Wait()     ' not on the UI thread: its awaits would wait for this very thread
            host.AddFiles(files)
            Dim it As List(Of PlaylistItem) = host.State().Playlist
            host.SetDuration(it(0).Id, 6534) : host.SetDuration(it(1).Id, 5420) : host.SetDuration(it(2).Id, 2710)
            Dim invite As String = host.InviteText()
            Dim g1 As GuestRoom = Task.Run(Function() GuestRoom.JoinAsync("Maria", New JoinOptions With {.CodeOrInvite = invite}, Nothing, CancellationToken.None)).Result
            Dim g2 As GuestRoom = Task.Run(Function() GuestRoom.JoinAsync("Nikos", New JoinOptions With {.CodeOrInvite = invite}, Nothing, CancellationToken.None)).Result
            Thread.Sleep(500)
            g2.ReportBuffering(True)

            Using f As New RoomForm(host) With {.DemoMode = True, .Size = New Size(1280, 760)}
                f.StartPosition = FormStartPosition.Manual
                f.Location = Point.Empty
                f.Show()
                Pump(800)
                f.AddDemoContent()
                Pump(600)
                Save(f, folder, "07-room-host-playlist", Sub(b) f.RenderOverlayInto(b))
                SelectTab(f, 0)
                Save(f, folder, "08-room-host-people", Sub(b) f.RenderOverlayInto(b))
                host.StartReadyCheck()
                Pump(400)
                host.SetReady(True)
                Pump(400)
                f.RefreshNow()
                Save(f, folder, "09-room-ready-check", Sub(b) f.RenderOverlayInto(b))
                host.CancelReadyCheck()
                SelectTab(f, 1)
                Save(f, folder, "10-room-chat", Sub(b) f.RenderOverlayInto(b))
                f.ShowFullscreenForScreenshot()
                Pump(600)
                Save(f, folder, "12-fullscreen", Sub(b) f.RenderOverlayInto(b))
                f.Close()
            End Using
            Using f As New RoomForm(g1) With {.DemoMode = True, .Size = New Size(1280, 760)}
                Save(f, folder, "11-room-guest", Sub(b) f.RenderOverlayInto(b))
                f.Close()
            End Using
            g1.Close() : g2.Close() : host.Close()
            Try
                Directory.Delete(tmp, True)
            Catch
            End Try
        End Sub

        Private Sub SelectTab(f As Form, i As Integer)
            For Each c As Control In AllControls(f)
                Dim t As TabStrip = TryCast(c, TabStrip)
                If t IsNot Nothing Then t.SelectedIndex = i
            Next
            Pump(300)
        End Sub

        Private Iterator Function AllControls(parent As Control) As IEnumerable(Of Control)
            For Each c As Control In parent.Controls
                Yield c
                For Each d As Control In AllControls(c)
                    Yield d
                Next
            Next
        End Function
    End Module

End Namespace

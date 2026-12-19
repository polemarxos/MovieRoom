Option Strict On
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports System.Globalization
Imports System.Windows.Forms

Namespace MovieRoom

    Public Class SettingsDialog
        Inherits DialogBase

        Private ReadOnly _name As New TextBox() With {.MaxLength = 24}
        Private ReadOnly _ptt As New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList}
        Private ReadOnly _mic As New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList}
        Private ReadOnly _chatOnVideo As New DarkCheck() With {.Text = "Show chat messages on the video"}
        Private ReadOnly _updates As New DarkCheck() With {.Text = "Check for MovieRoom updates at start"}
        Private ReadOnly _port As New TextBox()
        Private ReadOnly _server As New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList}
        Private _servers As List(Of SignalServerEntry)
        Private _chosen As String

        Public Shared ReadOnly PttKeys As String() = {"V", "B", "T", "CapsLock", "F1", "F2", "F3", "F4", "XButton1", "XButton2"}

        Public Sub New()
            MyBase.New("Settings", 560, 560)
            Dim s As AppSettings = AppSettings.Current
            Dim y As Integer = 2
            Place(Theme.MakeLabel("Your name", True), 0, y)
            Theme.StyleInput(_name) : _name.Text = s.Name
            Place(_name, 0, y + 22, ContentWidth)
            y += 66
            Place(Theme.MakeLabel("Push-to-talk key (hold it to speak)", True), 0, y)
            StyleCombo(_ptt)
            For Each k As String In PttKeys
                _ptt.Items.Add(If(k.StartsWith("XButton"), "Mouse side button " & k.Substring(7), k))
            Next
            _ptt.SelectedIndex = Math.Max(0, Array.IndexOf(PttKeys, s.PushToTalkKey))
            Place(_ptt, 0, y + 22, 220)
            y += 66
            Place(Theme.MakeLabel("Microphone", True), 0, y)
            StyleCombo(_mic)
            Dim mics As List(Of String) = VoiceChat.MicrophoneNames()
            If mics.Count = 0 Then mics.Add("(no microphone found)")
            For Each m As String In mics
                _mic.Items.Add(m)
            Next
            _mic.SelectedIndex = Math.Max(0, Math.Min(s.MicDevice, _mic.Items.Count - 1))
            Place(_mic, 0, y + 22, ContentWidth)
            y += 70
            Theme.StyleCheck(_chatOnVideo) : _chatOnVideo.Checked = s.ShowChatOnVideo
            Theme.StyleCheck(_updates) : _updates.Checked = s.CheckUpdates
            Place(_chatOnVideo, 0, y)
            Place(_updates, 0, y + 30)
            y += 72
            Place(Theme.MakeLabel("Hosting port", True), 0, y)
            Theme.StyleInput(_port) : _port.Text = s.Port.ToString(CultureInfo.InvariantCulture)
            Place(_port, 0, y + 22, 120)
            Place(Theme.MakeLabel("Signalling server (to swap addresses)", True), 150, y)
            StyleCombo(_server)
            s.EnsureServers()
            _servers = s.SignalServers.ConvertAll(Function(x) x.Copy())
            _chosen = s.SignalServer
            FillServers()
            Place(_server, 150, y + 22, ContentWidth - 150 - 116)
            Dim manage As New FlatButton() With {.Text = "Servers", .Glyph = Theme.IcoList, .Kind = ButtonStyle.Neutral, .Size = New Size(108, 30)}
            Place(manage, ContentWidth - 108, y + 21)
            AddHandler _server.SelectedIndexChanged, Sub(sender, e)
                                                         If _server.SelectedIndex >= 0 AndAlso _server.SelectedIndex < _servers.Count Then _chosen = _servers(_server.SelectedIndex).Url
                                                     End Sub
            AddHandler manage.Click, Sub(sender, e)
                                         Using d As New ServersDialog(_servers, _chosen)
                                             If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                             _servers = d.Servers
                                             _chosen = d.Chosen
                                             FillServers()
                                         End Using
                                     End Sub
            y += 70

            Dim tools As New FlatButton() With {.Text = "Update mpv player", .Glyph = Theme.IcoDown, .Kind = ButtonStyle.Neutral, .Size = New Size(190, 34)}
            Dim logs As New FlatButton() With {.Text = "Open log folder", .Glyph = Theme.IcoFolder, .Kind = ButtonStyle.Neutral, .Size = New Size(170, 34)}
            Place(tools, 0, y)
            Place(logs, 200, y)
            Dim mpvInfo As Label = Theme.MakeLabel(If(ToolsManager.HasMpv(), "Installed: " & If(ToolsManager.InstalledMpvBuild(), "mpv"), "mpv is not downloaded yet"), True, Theme.SmallFont)
            mpvInfo.MaximumSize = New Size(ContentWidth, 0)
            Place(mpvInfo, 0, y + 42)
            AddHandler tools.Click, Sub(sender, e)
                                        Using d As New ToolsDialog()
                                            Dim r As DialogResult = d.ShowDialog(Me)
                                            If r = DialogResult.Abort Then MessageBox.Show(Me, d.ErrorText, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                                        End Using
                                        mpvInfo.Text = If(ToolsManager.HasMpv(), "Installed: " & ToolsManager.InstalledMpvBuild(), "mpv is not downloaded yet")
                                    End Sub
            AddHandler logs.Click, Sub(sender, e)
                                       Try
                                           Process.Start(New ProcessStartInfo(AppPaths.DataFolder()) With {.UseShellExecute = True})
                                       Catch
                                       End Try
                                   End Sub

            Dim ok As FlatButton = AddButton("Save", ButtonStyle.Primary)
            Dim cancel As FlatButton = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler cancel.Click, Sub(sender, e) DialogResult = DialogResult.Cancel
            AddHandler ok.Click, Sub(sender, e)
                                     Dim port As Integer
                                     If Not Integer.TryParse(_port.Text.Trim(), port) OrElse port < 1024 OrElse port > 65000 Then
                                         MessageBox.Show(Me, "The port must be a number between 1024 and 65000.", "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Information)
                                         Return
                                     End If
                                     s.Name = Room.CleanName(_name.Text)
                                     s.PushToTalkKey = PttKeys(Math.Max(0, _ptt.SelectedIndex))
                                     s.MicDevice = Math.Max(0, _mic.SelectedIndex)
                                     s.ShowChatOnVideo = _chatOnVideo.Checked
                                     s.CheckUpdates = _updates.Checked
                                     s.Port = port
                                     s.SignalServers = _servers
                                     s.SignalServer = _chosen
                                     s.EnsureServers()
                                     s.Save()
                                     DialogResult = DialogResult.OK
                                 End Sub
        End Sub

        Private Sub FillServers()
            _server.Items.Clear()
            Dim pick As Integer = 0
            For i As Integer = 0 To _servers.Count - 1
                _server.Items.Add(_servers(i).Name & "  -  " & _servers(i).Url)
                If Signaling.SameServer(_servers(i).Url, _chosen) Then pick = i
            Next
            If _server.Items.Count > 0 Then _server.SelectedIndex = pick
        End Sub

        Public Shared Sub StyleCombo(c As ComboBox)
            c.FlatStyle = FlatStyle.Flat
            c.BackColor = Theme.Surface2
            c.ForeColor = Theme.Text
            c.Font = Theme.UiFont
        End Sub

        ''' <summary>The Keys value of a push-to-talk setting (mouse side buttons included).</summary>
        Public Shared Function PttKey(name As String) As Keys
            Select Case name
                Case "CapsLock" : Return Keys.CapsLock
                Case "XButton1" : Return Keys.XButton1
                Case "XButton2" : Return Keys.XButton2
                Case Else
                    Dim k As Keys
                    If [Enum].TryParse(name, k) Then Return k
                    Return Keys.V
            End Select
        End Function
    End Class

    ' ======================================================================================================

    ''' <summary>How subtitles look for this viewer only; changes show on the video right away.</summary>
    Public Class SubtitleStyleDialog
        Inherits DialogBase

        Private ReadOnly _style As SubtitleStyle
        Private ReadOnly _original As String
        Private ReadOnly _size As New Slider() With {.Minimum = 20, .Maximum = 90}
        Private ReadOnly _outline As New Slider() With {.Minimum = 0, .Maximum = 60}
        Private ReadOnly _pos As New Slider() With {.Minimum = 50, .Maximum = 100}
        Private ReadOnly _delay As New Slider() With {.Minimum = -100, .Maximum = 100}
        Private ReadOnly _bold As New DarkCheck() With {.Text = "Bold"}
        Private ReadOnly _box As New DarkCheck() With {.Text = "Dark box behind the text"}
        Private ReadOnly _override As New DarkCheck() With {.Text = "Use my style for styled (.ass) subtitles too"}
        Private ReadOnly _codepage As New ComboBox() With {.DropDownStyle = ComboBoxStyle.DropDownList}
        Private ReadOnly _textColor As New FlatButton() With {.Text = "Text colour", .Kind = ButtonStyle.Neutral, .Size = New Size(150, 32)}
        Private ReadOnly _edgeColor As New FlatButton() With {.Text = "Outline colour", .Kind = ButtonStyle.Neutral, .Size = New Size(150, 32)}
        Private ReadOnly _preview As New Panel() With {.BackColor = Color.FromArgb(40, 52, 70)}
        Private ReadOnly _delayLabel As Label = Theme.MakeLabel("", True)

        Public Shared ReadOnly CodePages As (Cp As Integer, Name As String)() = {
            (0, "Automatic (this PC's language)"), (1253, "Greek (Windows-1253)"), (1252, "Western European (Windows-1252)"),
            (1250, "Central European (Windows-1250)"), (1251, "Cyrillic (Windows-1251)"), (1254, "Turkish (Windows-1254)"),
            (1255, "Hebrew (Windows-1255)"), (1256, "Arabic (Windows-1256)")}

        ''' <summary>Called whenever a value changes (to show it on the video).</summary>
        Public Property LivePreview As Action(Of SubtitleStyle)

        Public Sub New(style As SubtitleStyle)
            MyBase.New("My subtitle style", 600, 600)
            _style = style
            _original = Text_Json(style)
            Dim w As Integer = ContentWidth
            _preview.Bounds = New Rectangle(0, 0, w, 110)
            AddHandler _preview.Paint, AddressOf PaintPreview
            Place(_preview, 0, 0, w)

            Dim y As Integer = 126
            Row("Size", _size, y) : y += 40
            Row("Outline", _outline, y) : y += 40
            Row("Height", _pos, y) : y += 40
            Row("Timing", _delay, y)
            _delayLabel.Location = New Point(Body.Padding.Left + w - 130, Body.Padding.Top + y + 2)
            Body.Controls.Add(_delayLabel)
            y += 44
            Place(_textColor, 0, y)
            Place(_edgeColor, 160, y)
            y += 46
            Theme.StyleCheck(_bold) : Theme.StyleCheck(_box) : Theme.StyleCheck(_override)
            Place(_bold, 0, y)
            Place(_box, 100, y)
            Place(_override, 0, y + 30)
            y += 66
            Place(Theme.MakeLabel("Subtitle files that are not UTF-8 are read as", True), 0, y)
            SettingsDialog.StyleCombo(_codepage)
            For Each c In CodePages
                _codepage.Items.Add(c.Name)
            Next
            Place(_codepage, 0, y + 22, 300)

            LoadValues()
            For Each sl As Slider In {_size, _outline, _pos, _delay}
                AddHandler sl.ValueChanged, Sub(s, e) Changed()
            Next
            For Each cb As CheckBox In {_bold, _box, _override}
                AddHandler cb.CheckedChanged, Sub(s, e) Changed()
            Next
            AddHandler _codepage.SelectedIndexChanged, Sub(s, e) Changed()
            AddHandler _textColor.Click, Sub(s, e) PickColor(True)
            AddHandler _edgeColor.Click, Sub(s, e) PickColor(False)

            Dim ok As FlatButton = AddButton("Done", ButtonStyle.Primary)
            Dim cancel As FlatButton = AddButton("Cancel", ButtonStyle.Neutral)
            Dim reset As FlatButton = AddButton("Reset", ButtonStyle.Ghost)
            AddHandler ok.Click, Sub(s, e)
                                     AppSettings.Current.Save()
                                     DialogResult = DialogResult.OK
                                 End Sub
            AddHandler cancel.Click, Sub(s, e)
                                         Restore(_original)
                                         DialogResult = DialogResult.Cancel
                                     End Sub
            AddHandler reset.Click, Sub(s, e)
                                        Restore(Text_Json(New SubtitleStyle()))
                                        LoadValues()
                                        Changed()
                                    End Sub
        End Sub

        Private Shared Function Text_Json(s As SubtitleStyle) As String
            Return System.Text.Json.JsonSerializer.Serialize(s)
        End Function

        Private Sub Restore(json As String)
            Dim o As SubtitleStyle = System.Text.Json.JsonSerializer.Deserialize(Of SubtitleStyle)(json)
            For Each p In GetType(SubtitleStyle).GetProperties()
                p.SetValue(_style, p.GetValue(o))
            Next
            LivePreview?.Invoke(_style)
        End Sub

        Private Sub Row(label As String, slider As Slider, y As Integer)
            Place(Theme.MakeLabel(label, True), 0, y + 2)
            Place(slider, 90, y, ContentWidth - 240)
        End Sub

        Private _loading As Boolean
        Private Sub LoadValues()
            _loading = True
            _size.Value = _style.FontSize
            _outline.Value = CInt(_style.OutlineSize * 10)
            _pos.Value = _style.Position
            _delay.Value = CInt(Math.Round(_style.Delay * 10))
            _bold.Checked = _style.Bold
            _box.Checked = _style.Background
            _override.Checked = _style.OverrideStyled
            Dim i As Integer = Array.FindIndex(CodePages, Function(c) c.Cp = _style.CodePage)
            _codepage.SelectedIndex = Math.Max(0, i)
            _loading = False
            UpdateDelayLabel()
        End Sub

        Private Sub UpdateDelayLabel()
            Dim d As Double = _delay.Value / 10.0
            _delayLabel.Text = If(d = 0, "on time", If(d > 0, d.ToString("0.0") & " s later", (-d).ToString("0.0") & " s earlier"))
        End Sub

        Private Sub Changed()
            If _loading Then Return
            _style.FontSize = _size.Value
            _style.OutlineSize = _outline.Value / 10.0
            _style.Position = _pos.Value
            _style.Delay = _delay.Value / 10.0
            _style.Bold = _bold.Checked
            _style.Background = _box.Checked
            _style.OverrideStyled = _override.Checked
            _style.CodePage = CodePages(Math.Max(0, _codepage.SelectedIndex)).Cp
            UpdateDelayLabel()
            _preview.Invalidate()
            LivePreview?.Invoke(_style)
        End Sub

        Private Sub PickColor(text As Boolean)
            Using cd As New ColorDialog() With {.FullOpen = True, .Color = ColorTranslator.FromHtml(If(text, _style.TextColor, _style.OutlineColor))}
                If cd.ShowDialog(Me) <> DialogResult.OK Then Return
                Dim hex As String = "#" & cd.Color.R.ToString("X2") & cd.Color.G.ToString("X2") & cd.Color.B.ToString("X2")
                If text Then _style.TextColor = hex Else _style.OutlineColor = hex
            End Using
            Changed()
        End Sub

        Private Sub PaintPreview(sender As Object, e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit
            ' a dusky "scene" so the colours can be judged
            Using b As New LinearGradientBrush(_preview.ClientRectangle, Color.FromArgb(70, 90, 120), Color.FromArgb(25, 28, 38), LinearGradientMode.Vertical)
                g.FillRectangle(b, _preview.ClientRectangle)
            End Using
            Dim sample As String = "Where were you last night?"
            Dim px As Single = Math.Max(9.0F, _style.FontSize * 0.42F)
            Using f As New Font("Segoe UI", px, If(_style.Bold, FontStyle.Bold, FontStyle.Regular), GraphicsUnit.Pixel)
                Dim sz As SizeF = g.MeasureString(sample, f)
                Dim y As Single = (_preview.Height - sz.Height - 6) * (_style.Position - 50) / 50.0F + 2
                Dim x As Single = (_preview.Width - sz.Width) / 2
                If _style.Background Then
                    Using b As New SolidBrush(Color.FromArgb(190, 0, 0, 0))
                        g.FillRectangle(b, x - 6, y - 2, sz.Width + 12, sz.Height + 4)
                    End Using
                End If
                Using path As New GraphicsPath()
                    path.AddString(sample, f.FontFamily, CInt(f.Style), f.Size, New PointF(x, y), StringFormat.GenericDefault)
                    If _style.OutlineSize > 0 AndAlso Not _style.Background Then
                        Using pen As New Pen(ColorTranslator.FromHtml(_style.OutlineColor), CSng(_style.OutlineSize * 1.6)) With {.LineJoin = LineJoin.Round}
                            g.DrawPath(pen, path)
                        End Using
                    End If
                    Using b As New SolidBrush(ColorTranslator.FromHtml(_style.TextColor))
                        g.FillPath(b, path)
                    End Using
                End Using
            End Using
        End Sub
    End Class

End Namespace

Option Strict On
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace MovieRoom

    ''' <summary>First window: your name, Host a room, Join a room.</summary>
    Public Class StartForm
        Inherits Form

        Private ReadOnly _name As New TextBox()
        Private ReadOnly _host As New BigChoice() With {.Title = "Host a room", .Description = "Pick a movie on this PC and invite friends", .Glyph = Theme.IcoPlay, .Accent = Theme.Red}
        Private ReadOnly _join As New BigChoice() With {.Title = "Join a room", .Description = "Enter a code or an invite link", .Glyph = Theme.IcoPeople, .Accent = Theme.Accent}
        Private ReadOnly _update As New LinkLabel() With {.AutoSize = True, .Visible = False, .LinkColor = Theme.Amber, .ActiveLinkColor = Theme.Amber, .BackColor = Color.Transparent}
        Private ReadOnly _settings As New FlatButton() With {.Text = "Settings", .Glyph = Theme.IcoSettings, .Kind = ButtonStyle.Ghost, .Size = New Size(118, 34), .ForeColor = Theme.Muted}
        Private ReadOnly _nameError As Label = Theme.MakeLabel("", False, Theme.SmallFont)
        Private _latest As UpdateInfo

        ''' <summary>Set when a room was opened; Program runs the room window next.</summary>
        Public Property OpenedRoom As Room

        Public Sub New()
            SuspendLayout()
            Theme.ApplyForm(Me)
            Text = "MovieRoom"
            FormBorderStyle = FormBorderStyle.FixedSingle
            MaximizeBox = False
            StartPosition = FormStartPosition.CenterScreen
            AutoScaleMode = AutoScaleMode.Dpi
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            ClientSize = New Size(520, 600)

            Dim logo As New PictureBox() With {.Size = New Size(96, 96), .SizeMode = PictureBoxSizeMode.Zoom, .Image = Theme.AppImage(256), .BackColor = Color.Transparent}
            logo.Location = New Point((ClientSize.Width - 96) \ 2, 34)
            Dim title As Label = Theme.MakeLabel("MovieRoom", False, Theme.BigFont)
            Dim subtitle As Label = Theme.MakeLabel("Watch movies together, in sync.", True)
            Controls.Add(logo)
            Controls.Add(title)
            Controls.Add(subtitle)
            CenterLabel(title, 136)
            CenterLabel(subtitle, 182)

            Dim nameLabel As Label = Theme.MakeLabel("Your name", True)
            nameLabel.Location = New Point(60, 230)
            Controls.Add(nameLabel)
            Theme.StyleInput(_name)
            _name.Bounds = New Rectangle(60, 254, 400, 28)
            _name.MaxLength = 24
            _name.Text = AppSettings.Current.Name
            Controls.Add(_name)
            _nameError.ForeColor = Theme.RedHover
            _nameError.Location = New Point(60, 288)
            Controls.Add(_nameError)

            _host.Bounds = New Rectangle(60, 316, 400, 84)
            _join.Bounds = New Rectangle(60, 414, 400, 84)
            Controls.Add(_host)
            Controls.Add(_join)

            _settings.Location = New Point(52, 540)
            Controls.Add(_settings)
            Dim ver As Label = Theme.MakeLabel("Version " & Updater.CurrentVersion().ToString(3), True, Theme.SmallFont)
            ver.Location = New Point(ClientSize.Width - 60 - TextRenderer.MeasureText(ver.Text, Theme.SmallFont).Width, 548)
            Controls.Add(ver)
            _update.Location = New Point(60, 512)
            Controls.Add(_update)

            AddHandler _host.Click, Sub(s, e) HostClicked()
            AddHandler _join.Click, Sub(s, e) JoinClicked()
            AddHandler _settings.Click, Sub(s, e)
                                            Using d As New SettingsDialog()
                                                d.ShowDialog(Me)
                                            End Using
                                            _name.Text = AppSettings.Current.Name
                                        End Sub
            AddHandler _update.LinkClicked, Sub(s, e) ShowUpdate()
            AddHandler _name.TextChanged, Sub(s, e) _nameError.Text = ""
            ResumeLayout(False)
        End Sub

        Private Sub CenterLabel(l As Label, y As Integer)
            Dim w As Integer = TextRenderer.MeasureText(l.Text, l.Font).Width
            l.Location = New Point((ClientSize.Width - w) \ 2, y)
        End Sub

        Protected Overrides Async Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            If _name.Text = "" Then _name.Focus() Else _host.Focus()
            If AppSettings.Current.CheckUpdates AndAlso Not Updater.IsDevBuild() Then
                Try
                    Dim info As UpdateInfo = Await Updater.GetLatestAsync()
                    If info IsNot Nothing AndAlso info.Version > Updater.CurrentVersion() AndAlso Not IsDisposed Then
                        _latest = info
                        _update.Text = "Update available: version " & info.Version.ToString(3) & " (click to install)"
                        _update.Visible = True
                    End If
                Catch ex As Exception
                    Log.Write("Update check failed", ex)
                End Try
            End If
        End Sub

        Private Function CheckName() As Boolean
            Dim n As String = _name.Text.Trim()
            If n = "" Then
                _nameError.Text = "Type the name others will see."
                _name.Focus()
                Return False
            End If
            AppSettings.Current.Name = Room.CleanName(n)
            AppSettings.Current.Save()
            Return True
        End Function

        Private Async Sub HostClicked()
            If Not CheckName() OrElse Not ToolsDialog.EnsureMpv(Me) Then Return
            Using d As New HostDialog()
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                Dim room As New HostRoom(AppSettings.Current.Name, d.Options())
                Enabled = False
                Cursor = Cursors.WaitCursor
                Try
                    ' the listener starts at once; UPnP, STUN and signalling carry on in the room window
                    Dim startTask As Task = Task.Run(Function() room.StartAsync())
                    Await Task.WhenAny(startTask, Task.Delay(1500))
                    If startTask.IsFaulted Then Throw startTask.Exception.InnerException
                    OpenedRoom = room
                    Close()
                Catch ex As Exception
                    Log.Write("Could not open the room", ex)
                    room.Close()
                    MessageBox.Show(Me, "The room could not be opened: " & ex.Message, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                Finally
                    Enabled = True
                    Cursor = Cursors.Default
                End Try
            End Using
        End Sub

        Private Sub JoinClicked()
            If Not CheckName() OrElse Not ToolsDialog.EnsureMpv(Me) Then Return
            Using d As New JoinDialog()
                If d.ShowDialog(Me) = DialogResult.OK AndAlso d.Result IsNot Nothing Then
                    OpenedRoom = d.Result
                    Close()
                End If
            End Using
        End Sub

        Private _downloading As Boolean

        Private Async Sub ShowUpdate()
            If _latest Is Nothing OrElse _downloading Then Return
            Dim notes As String = Updater.SimpleNotes(_latest.Notes)
            Dim msg As String = "MovieRoom " & _latest.Version.ToString(3) & " is available (you have " & Updater.CurrentVersion().ToString(3) & ")." &
                                If(notes <> "", Environment.NewLine & Environment.NewLine & notes, "") & Environment.NewLine & Environment.NewLine & "Install it now? MovieRoom restarts by itself."
            If MessageBox.Show(Me, msg, "Update MovieRoom", MessageBoxButtons.YesNo, MessageBoxIcon.Information) <> DialogResult.Yes Then Return
            ' a disabled LinkLabel is drawn faded and hard to read, so keep it enabled and just ignore clicks
            _downloading = True
            _update.LinkColor = Theme.Text
            _update.ActiveLinkColor = Theme.Text
            _update.LinkBehavior = LinkBehavior.NeverUnderline
            _update.Cursor = Cursors.Default
            _update.Text = "Downloading the update..."
            Try
                Dim exe As String = Await Updater.PrepareAsync(_latest, Sub(p) SafeBeginInvoke(Me, Sub() _update.Text = "Downloading the update... " & p & "%"))
                Updater.LaunchSwap(exe)
                Application.Exit()
            Catch ex As Exception
                Log.Write("Update failed", ex)
                _downloading = False
                _update.LinkColor = Theme.Amber
                _update.ActiveLinkColor = Theme.Amber
                _update.LinkBehavior = LinkBehavior.SystemDefault
                _update.Cursor = Cursors.Hand
                _update.Text = "Update failed (click to try again)"
                MessageBox.Show(Me, "The update failed: " & ex.Message, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Sub
    End Class

    ''' <summary>Large clickable card with an icon circle, title and description.</summary>
    Public Class BigChoice
        Inherits Control
        Private _hover As Boolean
        Public Property Title As String = ""
        Public Property Description As String = ""
        Public Property Glyph As String = ""
        Public Property Accent As Color = Theme.Accent

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
            Cursor = Cursors.Hand
        End Sub

        Protected Overrides Sub OnMouseEnter(e As EventArgs)
            _hover = True : Invalidate() : MyBase.OnMouseEnter(e)
        End Sub
        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            _hover = False : Invalidate() : MyBase.OnMouseLeave(e)
        End Sub
        Protected Overrides Sub OnGotFocus(e As EventArgs)
            Invalidate() : MyBase.OnGotFocus(e)
        End Sub
        Protected Overrides Sub OnLostFocus(e As EventArgs)
            Invalidate() : MyBase.OnLostFocus(e)
        End Sub
        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then OnClick(EventArgs.Empty)
            MyBase.OnKeyDown(e)
        End Sub
        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            Focus() : MyBase.OnMouseDown(e)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(Parent.BackColor)
            Using p As GraphicsPath = Theme.RoundRect(New RectangleF(0.5F, 0.5F, Width - 1.0F, Height - 1.0F), Theme.PxF(Me, 14))
                Using b As New SolidBrush(If(_hover, Theme.Surface2, Theme.Surface))
                    g.FillPath(b, p)
                End Using
                Using pen As New Pen(If(Focused OrElse _hover, Accent, Theme.Border), If(Focused, 2.0F, 1.0F))
                    g.DrawPath(pen, p)
                End Using
            End Using
            Dim k As Func(Of Integer, Integer) = Function(v) Theme.Px(Me, v)
            Dim circle As New Rectangle(k(18), (Height - k(48)) \ 2, k(48), k(48))
            Using b As New SolidBrush(Accent)
                g.FillEllipse(b, circle)
            End Using
            TextRenderer.DrawText(g, Glyph, Theme.IconFontBig, circle, Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            TextRenderer.DrawText(g, Title, Theme.TitleFont, New Rectangle(k(82), Height \ 2 - k(32), Width - k(100), k(32)), Theme.Text, TextFormatFlags.NoPadding Or TextFormatFlags.Bottom)
            TextRenderer.DrawText(g, Description, Theme.UiFont, New Rectangle(k(82), Height \ 2 + k(4), Width - k(100), k(24)), Theme.Muted, TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis)
            ' chevron
            TextRenderer.DrawText(g, ChrW(&HE76C), Theme.IconFont, New Rectangle(Width - k(40), 0, k(24), Height), Theme.Muted, TextFormatFlags.VerticalCenter Or TextFormatFlags.HorizontalCenter)
        End Sub
    End Class

End Namespace

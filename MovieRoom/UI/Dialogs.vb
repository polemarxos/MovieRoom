Option Strict On
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace MovieRoom

    ''' <summary>Common look of every dialog: title, content area, buttons at the bottom right.</summary>
    Public Class DialogBase
        Inherits Form

        Protected ReadOnly Body As New Panel() With {.Dock = DockStyle.Fill, .Padding = New Padding(24, 8, 24, 8), .BackColor = Theme.Bg}
        Protected ReadOnly Footer As New FlowLayoutPanel() With {.Dock = DockStyle.Bottom, .Height = 64, .FlowDirection = FlowDirection.RightToLeft,
                                                                 .Padding = New Padding(16, 14, 16, 14), .BackColor = Theme.Surface}
        Private ReadOnly _title As New Label() With {.Dock = DockStyle.Top, .Height = 58, .Padding = New Padding(22, 16, 22, 0), .Font = Theme.TitleFont,
                                                       .ForeColor = Theme.Text, .BackColor = Theme.Bg}

        Public Sub New(title As String, clientW As Integer, clientH As Integer)
            SuspendLayout()          ' resumed in OnLoad, after the subclass placed its controls (lets Windows scale them for the screen)
            _designWidth = clientW
            Theme.ApplyForm(Me)
            Text = title
            _title.Text = title
            FormBorderStyle = FormBorderStyle.FixedDialog
            MaximizeBox = False
            MinimizeBox = False
            ShowInTaskbar = False
            StartPosition = FormStartPosition.CenterParent
            AutoScaleMode = AutoScaleMode.Dpi
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            ClientSize = New Size(clientW, clientH)
            Controls.Add(Body)
            Controls.Add(Footer)
            Controls.Add(_title)
        End Sub

        Protected Function AddButton(text As String, kind As ButtonStyle, Optional width As Integer = 120) As FlatButton
            Dim b As New FlatButton() With {.Text = text, .Kind = kind, .Size = New Size(width, 36), .Margin = New Padding(8, 0, 0, 0)}
            Footer.Controls.Add(b)
            Return b
        End Function

        ''' <summary>Places a control in the body at (x, y) relative to the padding.</summary>
        Protected Function Place(Of T As Control)(c As T, x As Integer, y As Integer, Optional width As Integer = -1) As T
            c.Location = New Point(Body.Padding.Left + x, Body.Padding.Top + y)
            If width > 0 Then c.Width = width
            Body.Controls.Add(c)
            Return c
        End Function

        ''' <summary>Usable width of the body at 96 DPI (controls are placed at 96 DPI; Windows scales them).</summary>
        Protected ReadOnly Property ContentWidth As Integer
            Get
                Return _designWidth - Body.Padding.Horizontal
            End Get
        End Property
        Private ReadOnly _designWidth As Integer

        Protected Overrides Sub OnLoad(e As EventArgs)
            ResumeLayout(True)
            MyBase.OnLoad(e)
        End Sub
    End Class

    Public Module UiHelpers
        ''' <summary>BeginInvoke that does nothing once the window is gone (late progress reports).</summary>
        Public Sub SafeBeginInvoke(c As Control, a As Action)
            Try
                If c IsNot Nothing AndAlso c.IsHandleCreated AndAlso Not c.IsDisposed Then c.BeginInvoke(a)
            Catch ex As ObjectDisposedException
            Catch ex As InvalidOperationException
            End Try
        End Sub
    End Module

    ''' <summary>Choice card with a radio-like dot (Stream / Sync).</summary>
    Public Class ChoiceCard
        Inherits Control

        Private _checked As Boolean
        Private _hover As Boolean
        Public Property Title As String = ""
        Public Property Description As String = ""
        Public Event CheckedChanged As EventHandler

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.Selectable, True)
            Cursor = Cursors.Hand
            Size = New Size(300, 78)
        End Sub

        Public Property Checked As Boolean
            Get
                Return _checked
            End Get
            Set(v As Boolean)
                If v = _checked Then Return
                _checked = v
                Invalidate()
                If v AndAlso Parent IsNot Nothing Then
                    For Each c As Control In Parent.Controls
                        Dim other As ChoiceCard = TryCast(c, ChoiceCard)
                        If other IsNot Nothing AndAlso other IsNot Me Then other.Checked = False
                    Next
                End If
                RaiseEvent CheckedChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Protected Overrides Sub OnClick(e As EventArgs)
            Checked = True : Focus() : MyBase.OnClick(e)
        End Sub
        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            If e.KeyCode = Keys.Space Then Checked = True
            MyBase.OnKeyDown(e)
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

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(Parent.BackColor)
            Dim r As New RectangleF(0.5F, 0.5F, Width - 1.0F, Height - 1.0F)
            Dim k As Func(Of Integer, Integer) = Function(v) Theme.Px(Me, v)
            Using p As GraphicsPath = Theme.RoundRect(r, k(10))
                Using b As New SolidBrush(If(_checked, Color.FromArgb(28, 37, 64), If(_hover, Theme.Surface2, Theme.Surface)))
                    g.FillPath(b, p)
                End Using
                Using pen As New Pen(If(_checked, Theme.Accent, If(Focused, Theme.Muted, Theme.Border)), If(_checked, 2.0F, 1.0F))
                    g.DrawPath(pen, p)
                End Using
            End Using
            Dim dot As New Rectangle(k(16), k(18), k(18), k(18))
            Using pen As New Pen(If(_checked, Theme.Accent, Theme.Muted), 2.0F)
                g.DrawEllipse(pen, dot)
            End Using
            If _checked Then
                Using b As New SolidBrush(Theme.Accent)
                    g.FillEllipse(b, Rectangle.Inflate(dot, -k(4), -k(4)))
                End Using
            End If
            TextRenderer.DrawText(g, Title, Theme.UiBold, New Rectangle(k(46), k(14), Width - k(56), k(24)), Theme.Text, TextFormatFlags.NoPadding Or TextFormatFlags.EndEllipsis)
            TextRenderer.DrawText(g, Description, Theme.SmallFont, New Rectangle(k(46), k(38), Width - k(58), Height - k(42)), Theme.Muted, TextFormatFlags.NoPadding Or TextFormatFlags.WordBreak)
        End Sub
    End Class

    ' ======================================================================================================

    Public Class HostDialog
        Inherits DialogBase

        Private ReadOnly _stream As New ChoiceCard() With {.Title = "Stream from my PC", .Description = "Friends don't need the file. It is sent from this PC, so your upload speed matters."}
        Private ReadOnly _sync As New ChoiceCard() With {.Title = "Everyone has the same file", .Description = "Only play, pause and seeking are shared. Best quality, almost no internet needed."}
        Private ReadOnly _password As New TextBox() With {.UseSystemPasswordChar = True}
        Private ReadOnly _hostOnly As New DarkCheck() With {.Text = "Only I can play, pause and seek"}
        Private ReadOnly _autoPause As New DarkCheck() With {.Text = "Pause for everyone while someone is loading"}

        Public Sub New()
            MyBase.New("Host a room", 560, 470)
            Dim s As AppSettings = AppSettings.Current
            Place(Theme.MakeLabel("How will everyone watch?", True), 0, 4)
            Place(_stream, 0, 30, ContentWidth)
            Place(_sync, 0, 116, ContentWidth)
            _stream.Checked = (s.LastMode = 0)
            _sync.Checked = (s.LastMode = 1)
            Place(Theme.MakeLabel("Room password (optional)", True), 0, 212)
            Theme.StyleInput(_password)
            Place(_password, 0, 236, ContentWidth)
            Theme.StyleCheck(_hostOnly)
            Theme.StyleCheck(_autoPause)
            _hostOnly.Checked = s.LastHostOnly
            _autoPause.Checked = s.LastAutoPause
            Place(_hostOnly, 0, 282)
            Place(_autoPause, 0, 312)

            Dim create As FlatButton = AddButton("Create room", ButtonStyle.Primary, 140)
            Dim cancel As FlatButton = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler create.Click, Sub(sender, e)
                                         s.LastMode = If(_sync.Checked, 1, 0)
                                         s.LastHostOnly = _hostOnly.Checked
                                         s.LastAutoPause = _autoPause.Checked
                                         s.Save()
                                         DialogResult = DialogResult.OK
                                     End Sub
            AddHandler cancel.Click, Sub(sender, e) DialogResult = DialogResult.Cancel
            AddHandler _password.KeyDown, Sub(sender, e) If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : create.PerformClick()
        End Sub

        Public Function Options() As HostOptions
            Dim s As AppSettings = AppSettings.Current
            Return New HostOptions With {.Mode = If(_sync.Checked, RoomMode.Sync, RoomMode.Stream), .Password = _password.Text,
                                         .HostOnly = _hostOnly.Checked, .AutoPause = _autoPause.Checked, .Port = s.Port, .SignalServer = s.SignalServer}
        End Function
    End Class

    ' ======================================================================================================

    Public Class JoinDialog
        Inherits DialogBase

        Private ReadOnly _code As New TextBox()
        Private ReadOnly _password As New TextBox() With {.UseSystemPasswordChar = True}
        Private ReadOnly _status As Label = Theme.MakeLabel("", True)
        Private ReadOnly _join As FlatButton
        Private ReadOnly _cancel As FlatButton
        Private _cts As CancellationTokenSource
        Private ReadOnly _spinner As New Spinner() With {.Visible = False}

        Public Property Result As GuestRoom

        Public Sub New(Optional prefill As String = "")
            MyBase.New("Join a room", 520, 360)
            Place(Theme.MakeLabel("Room code or invite link", True), 0, 4)
            Theme.StyleInput(_code)
            _code.Font = Theme.CodeFont
            Place(_code, 0, 28, ContentWidth)
            Place(Theme.MakeLabel("Room password (if the host set one)", True), 0, 82)
            Theme.StyleInput(_password)
            Place(_password, 0, 106, ContentWidth)
            Place(_spinner, 0, 158)
            _status.MaximumSize = New Size(ContentWidth - 32, 0)
            Place(_status, 30, 156)

            _join = AddButton("Join", ButtonStyle.Primary)
            _cancel = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler _join.Click, AddressOf JoinClicked
            AddHandler _cancel.Click, Sub(s, e)
                                          If _cts IsNot Nothing Then _cts.Cancel() Else DialogResult = DialogResult.Cancel
                                      End Sub
            AddHandler _code.KeyDown, Sub(s, e) If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : _join.PerformClick()
            AddHandler _password.KeyDown, Sub(s, e) If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : _join.PerformClick()

            If prefill <> "" Then
                _code.Text = prefill
            Else
                ' a code or invite on the clipboard is filled in for you
                Try
                    Dim clip As String = If(Clipboard.ContainsText(), Clipboard.GetText().Trim(), "")
                    Dim c As String = Nothing
                    Dim cands As Collections.Generic.List(Of String) = Nothing
                    If clip.Length < 4000 AndAlso RoomCode.ParseJoinText(clip, c, cands) Then _code.Text = If(clip.Contains(RoomCode.InvitePrefix), clip, c)
                Catch
                End Try
            End If
        End Sub

        Private Async Sub JoinClicked(sender As Object, e As EventArgs)
            If _cts IsNot Nothing Then Return
            Dim code As String = Nothing
            Dim cands As Collections.Generic.List(Of String) = Nothing
            If Not RoomCode.ParseJoinText(_code.Text, code, cands) Then
                ShowStatus("That doesn't look like a room code. It has 8 letters and numbers, like K7PQ-2XMD.", True)
                _code.Focus()
                Return
            End If
            _cts = New CancellationTokenSource()
            _join.Enabled = False
            _code.Enabled = False
            _password.Enabled = False
            _spinner.Visible = True
            Try
                Dim s As AppSettings = AppSettings.Current
                Dim opt As New JoinOptions With {.CodeOrInvite = _code.Text, .Password = _password.Text, .SignalServer = s.SignalServer}
                Dim progress As Action(Of String) = Sub(t) SafeBeginInvoke(Me, Sub() ShowStatus(t, False))
                Result = Await Task.Run(Function() GuestRoom.JoinAsync(s.Name, opt, progress, _cts.Token))
                s.RecentCodes.Remove(code)
                s.RecentCodes.Insert(0, code)
                While s.RecentCodes.Count > 5
                    s.RecentCodes.RemoveAt(5)
                End While
                s.Save()
                DialogResult = DialogResult.OK
            Catch ex As OperationCanceledException
                ShowStatus("Cancelled.", False)
            Catch ex As JoinException
                ShowStatus(ex.Message, True)
            Catch ex As Exception
                Log.Write("Join failed", ex)
                ShowStatus("Couldn't join: " & ex.Message, True)
            Finally
                _cts = Nothing
                If Not IsDisposed Then
                    _join.Enabled = True
                    _code.Enabled = True
                    _password.Enabled = True
                    _spinner.Visible = False
                End If
            End Try
        End Sub

        Private Sub ShowStatus(text As String, isError As Boolean)
            If IsDisposed Then Return
            _status.Text = text
            _status.ForeColor = If(isError, Theme.RedHover, Theme.Muted)
            _status.Left = If(_spinner.Visible, Body.Padding.Left + 30, Body.Padding.Left)
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            _cts?.Cancel()
            MyBase.OnFormClosing(e)
        End Sub
    End Class

    ''' <summary>Small spinning arc.</summary>
    Public Class Spinner
        Inherits Control
        Private ReadOnly _t As New System.Windows.Forms.Timer() With {.Interval = 40}
        Private _angle As Integer

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.SupportsTransparentBackColor, True)
            BackColor = Color.Transparent
            Size = New Size(20, 20)
            AddHandler _t.Tick, Sub(s, e)
                                    _angle = (_angle + 24) Mod 360
                                    Invalidate()
                                End Sub
        End Sub

        Protected Overrides Sub OnVisibleChanged(e As EventArgs)
            _t.Enabled = Visible
            MyBase.OnVisibleChanged(e)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias
            Using p As New Pen(Theme.Accent, 2.5F)
                e.Graphics.DrawArc(p, 2, 2, Width - 5, Height - 5, _angle, 270)
            End Using
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _t.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class

    ''' <summary>Thin progress bar in the app's colours (-1 = busy, no percentage).</summary>
    Public Class ThinProgress
        Inherits Control
        Private _value As Integer = -1
        Private ReadOnly _t As New System.Windows.Forms.Timer() With {.Interval = 30}
        Private _phase As Single

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            Height = 6
            BackColor = Theme.Surface2
            AddHandler _t.Tick, Sub(s, e)
                                    _phase = (_phase + 0.02F) Mod 1.4F
                                    Invalidate()
                                End Sub
            _t.Start()
        End Sub

        Public Property Value As Integer
            Get
                Return _value
            End Get
            Set(v As Integer)
                _value = Math.Min(100, v)
                _t.Enabled = (_value < 0)
                Invalidate()
            End Set
        End Property

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            e.Graphics.Clear(BackColor)
            Using b As New SolidBrush(Theme.Accent)
                If _value >= 0 Then
                    e.Graphics.FillRectangle(b, 0, 0, CInt(Width * _value / 100.0), Height)
                Else
                    Dim x As Integer = CInt((_phase - 0.4F) * Width)
                    e.Graphics.FillRectangle(b, x, 0, CInt(Width * 0.4F), Height)
                End If
            End Using
        End Sub

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then _t.Dispose()
            MyBase.Dispose(disposing)
        End Sub
    End Class

    ' ======================================================================================================

    ''' <summary>Downloads mpv into the tools folder, with progress.</summary>
    Public Class ToolsDialog
        Inherits DialogBase

        Private ReadOnly _label As Label = Theme.MakeLabel("Preparing...")
        Private ReadOnly _bar As New ThinProgress()
        Private ReadOnly _cts As New CancellationTokenSource()
        Private ReadOnly _cancel As FlatButton
        Public Property ErrorText As String = ""
        ''' <summary>False for the GUI check (show the window without downloading).</summary>
        Public Property StartDownload As Boolean = True

        Public Sub New()
            MyBase.New("Getting the video player", 520, 250)
            Dim intro As Label = Theme.MakeLabel("MovieRoom plays movies with mpv, a free open-source player. It is downloaded once from GitHub " &
                                                 "into the ""tools"" folder next to MovieRoom (about 35 MB).", True)
            intro.MaximumSize = New Size(ContentWidth, 0)
            Place(intro, 0, 2)
            _label.MaximumSize = New Size(ContentWidth, 0)
            Place(_label, 0, 70)
            Place(_bar, 0, 100, ContentWidth)
            _cancel = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler _cancel.Click, Sub(s, e) _cts.Cancel()
        End Sub

        Protected Overrides Async Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            If Not StartDownload Then
                Progress("Downloading mpv (mpv-x86_64-20261214-git-1a2b3c4.7z)...", 42)
                Return
            End If
            Try
                Await Task.Run(Function() ToolsManager.InstallMpvAsync(Sub(text, pct) SafeBeginInvoke(Me, Sub() Progress(text, pct)), _cts.Token))
                DialogResult = DialogResult.OK
            Catch ex As OperationCanceledException
                DialogResult = DialogResult.Cancel
            Catch ex As Exception
                Log.Write("Tool download failed", ex)
                ErrorText = ex.Message
                DialogResult = DialogResult.Abort
            End Try
        End Sub

        Private Sub Progress(text As String, pct As Integer)
            If IsDisposed Then Return
            _label.Text = If(pct >= 0 AndAlso pct < 100, text & "  " & pct & "%", text)
            _bar.Value = pct
        End Sub

        ''' <summary>Makes sure mpv is there; asks to download it when it isn't. False when the user can't continue.</summary>
        Public Shared Function EnsureMpv(owner As IWin32Window) As Boolean
            If ToolsManager.HasMpv() Then Return True
            Using d As New ToolsDialog()
                Dim r As DialogResult = d.ShowDialog(owner)
                If r = DialogResult.OK Then Return True
                If r = DialogResult.Abort Then
                    MessageBox.Show(owner, "The video player could not be downloaded:" & Environment.NewLine & Environment.NewLine & d.ErrorText,
                                    "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End If
                Return False
            End Using
        End Function
    End Class

End Namespace

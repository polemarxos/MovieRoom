Option Strict On
Imports System.Collections.Generic
Imports System.Linq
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
        Private ReadOnly _roomName As New TextBox() With {.MaxLength = 40}
        Private ReadOnly _password As New TextBox() With {.UseSystemPasswordChar = True}
        Private ReadOnly _hostOnly As New DarkCheck() With {.Text = "Only I can play, pause and seek"}
        Private ReadOnly _autoPause As New DarkCheck() With {.Text = "Pause for everyone while someone is loading"}
        Private ReadOnly _showLan As New DarkCheck() With {.Text = "Show the room to people on my network (home Wi-Fi)"}
        Private ReadOnly _showPublic As New DarkCheck() With {.Text = "Show the room in the public list (anyone can see and join it)"}
        Private ReadOnly _publicHint As Label = Theme.MakeLabel("Tip: set a password for a public room, and tell it only to your friends.", True, Theme.SmallFont)

        Public Sub New()
            MyBase.New("Host a room", 580, 620)
            Dim s As AppSettings = AppSettings.Current
            Place(Theme.MakeLabel("How will everyone watch?", True), 0, 4)
            Place(_stream, 0, 30, ContentWidth)
            Place(_sync, 0, 116, ContentWidth)
            _stream.Checked = (s.LastMode = 0)
            _sync.Checked = (s.LastMode = 1)
            Dim half As Integer = (ContentWidth - 16) \ 2
            Place(Theme.MakeLabel("Room name", True), 0, 212)
            Theme.StyleInput(_roomName)
            _roomName.Text = If(s.LastRoomName <> "", s.LastRoomName, Room.CleanName(s.Name) & "'s room")
            Place(_roomName, 0, 236, half)
            Place(Theme.MakeLabel("Password (optional)", True), half + 16, 212)
            Theme.StyleInput(_password)
            Place(_password, half + 16, 236, half)
            For Each c As DarkCheck In {_hostOnly, _autoPause, _showLan, _showPublic}
                Theme.StyleCheck(c)
            Next
            _hostOnly.Checked = s.LastHostOnly
            _autoPause.Checked = s.LastAutoPause
            _showLan.Checked = s.LastShowLan
            _showPublic.Checked = s.LastShowPublic
            Place(_hostOnly, 0, 284)
            Place(_autoPause, 0, 314)
            Place(_showLan, 0, 354)
            Place(_showPublic, 0, 384)
            _publicHint.MaximumSize = New Size(ContentWidth - 28, 0)
            Place(_publicHint, 28, 410)
            _publicHint.Visible = _showPublic.Checked
            AddHandler _showPublic.CheckedChanged, Sub(sender, e) _publicHint.Visible = _showPublic.Checked

            Dim create As FlatButton = AddButton("Create room", ButtonStyle.Primary, 140)
            Dim cancel As FlatButton = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler create.Click, Sub(sender, e)
                                         s.LastMode = If(_sync.Checked, 1, 0)
                                         s.LastHostOnly = _hostOnly.Checked
                                         s.LastAutoPause = _autoPause.Checked
                                         s.LastShowLan = _showLan.Checked
                                         s.LastShowPublic = _showPublic.Checked
                                         s.LastRoomName = _roomName.Text.Trim()
                                         s.Save()
                                         DialogResult = DialogResult.OK
                                     End Sub
            AddHandler cancel.Click, Sub(sender, e) DialogResult = DialogResult.Cancel
            AddHandler _password.KeyDown, Sub(sender, e) If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : create.PerformClick()
        End Sub

        Public Function Options() As HostOptions
            Dim s As AppSettings = AppSettings.Current
            Return New HostOptions With {.Mode = If(_sync.Checked, RoomMode.Sync, RoomMode.Stream), .Password = _password.Text,
                                         .HostOnly = _hostOnly.Checked, .AutoPause = _autoPause.Checked, .Port = s.Port, .SignalServer = s.SignalServer,
                                         .RoomName = _roomName.Text.Trim(), .ShowOnLan = _showLan.Checked, .ShowPublic = _showPublic.Checked}
        End Function
    End Class

    ' ======================================================================================================

    Public Class JoinDialog
        Inherits DialogBase

        Private ReadOnly _rooms As New RoomListBox()
        Private ReadOnly _empty As Label = Theme.MakeLabel("Looking for rooms...", True)
        Private ReadOnly _refresh As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = ChrW(&HE72C), .Text = "Refresh", .Size = New Size(110, 30), .ForeColor = Theme.Muted}
        Private ReadOnly _code As New TextBox()
        Private ReadOnly _password As New TextBox() With {.UseSystemPasswordChar = True}
        Private ReadOnly _status As Label = Theme.MakeLabel("", True)
        Private ReadOnly _join As FlatButton
        Private ReadOnly _cancel As FlatButton
        Private _cts As CancellationTokenSource
        Private ReadOnly _spinner As New Spinner() With {.Visible = False}
        Private ReadOnly _lan As New LanBrowser()
        Private ReadOnly _found As New Dictionary(Of String, RoomInfo)          ' code -> best entry
        Private ReadOnly _pruneTimer As New System.Windows.Forms.Timer() With {.Interval = 2000}
        Private _searching As Boolean
        Private _selected As RoomInfo

        Public Property Result As GuestRoom
        ''' <summary>GUI check: no network, sample rooms instead.</summary>
        Public Property DemoMode As Boolean

        Public Sub New(Optional prefill As String = "")
            MyBase.New("Join a room", 580, 640)
            Place(Theme.MakeLabel("Available rooms", False, Theme.UiBold), 0, 4)
            Place(_refresh, ContentWidth - 110, 0)
            _rooms.Size = New Size(ContentWidth, 250)
            Place(_rooms, 0, 34)
            _empty.AutoSize = False
            _empty.TextAlign = ContentAlignment.MiddleCenter
            _empty.BackColor = Theme.Surface
            _empty.Size = New Size(ContentWidth - 2, 248)
            Place(_empty, 1, 35)
            _empty.BringToFront()

            Place(Theme.MakeLabel("Or type a room code or invite link", True), 0, 300)
            Theme.StyleInput(_code)
            _code.Font = Theme.CodeFont
            Place(_code, 0, 324, ContentWidth)
            Place(Theme.MakeLabel("Room password (if the host set one)", True), 0, 378)
            Theme.StyleInput(_password)
            Place(_password, 0, 402, ContentWidth)
            Place(_spinner, 0, 448)
            _status.MaximumSize = New Size(ContentWidth - 32, 0)
            Place(_status, 30, 446)

            _join = AddButton("Join", ButtonStyle.Primary)
            _cancel = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler _join.Click, AddressOf JoinClicked
            AddHandler _cancel.Click, Sub(s, e)
                                          If _cts IsNot Nothing Then _cts.Cancel() Else DialogResult = DialogResult.Cancel
                                      End Sub
            AddHandler _code.KeyDown, Sub(s, e) If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : _join.PerformClick()
            AddHandler _password.KeyDown, Sub(s, e) If e.KeyCode = Keys.Enter Then e.SuppressKeyPress = True : _join.PerformClick()
            AddHandler _code.TextChanged, Sub(s, e)
                                              ' typing another code forgets the room picked in the list
                                              If _selected IsNot Nothing AndAlso RoomCode.Normalize(_code.Text) <> _selected.Code Then
                                                  _selected = Nothing
                                                  _rooms.ClearSelected()
                                              End If
                                          End Sub
            AddHandler _rooms.SelectedIndexChanged, Sub(s, e) RoomPicked()
            AddHandler _rooms.DoubleClick, Sub(s, e)
                                               If _selected IsNot Nothing AndAlso (Not _selected.Locked OrElse _password.Text <> "") Then _join.PerformClick()
                                           End Sub
            AddHandler _refresh.Click, Sub(s, e) SearchOnline()
            AddHandler _pruneTimer.Tick, Sub(s, e) PruneLan()

            If prefill <> "" Then
                _code.Text = prefill
            Else
                ' a code or invite on the clipboard is filled in for you
                Try
                    Dim clip As String = If(Clipboard.ContainsText(), Clipboard.GetText().Trim(), "")
                    Dim c As String = Nothing
                    Dim cands As List(Of String) = Nothing
                    If clip.Length < 4000 AndAlso RoomCode.ParseJoinText(clip, c, cands) Then _code.Text = If(clip.Contains(RoomCode.InvitePrefix), clip, c)
                Catch
                End Try
            End If
        End Sub

        Protected Overrides Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            If DemoMode Then
                Dim now As DateTime = DateTime.UtcNow
                AddRoom(New RoomInfo With {.Code = "K7PQ-2XMD", .Name = "Friday movie night", .HostName = "Nikos", .Title = "The Grand Adventure (2024)", .People = 3, .Source = RoomSource.Lan, .Candidates = New List(Of String) From {"192.168.1.20:47800"}})
                AddRoom(New RoomInfo With {.Code = "MRTN-4QHA", .Name = "Maria's room", .HostName = "Maria", .Title = "Night at the Lighthouse", .People = 2, .Locked = True, .Source = RoomSource.Recent})
                AddRoom(New RoomInfo With {.Code = "XC9D-VWKE", .Name = "Classic cinema club", .HostName = "Giorgos", .Title = "", .People = 6, .Locked = True, .Mode = RoomMode.Sync, .Source = RoomSource.PublicList})
                _rooms.SelectedIndex = 1
                Return
            End If
            If Not _lan.Start() Then Log.Write("Local room search is off (port " & RoomDirectory.LanPort & " busy)")
            AddHandler _lan.RoomSeen, Sub(info) SafeBeginInvoke(Me, Sub() AddRoom(info))
            _pruneTimer.Start()
            SearchOnline()
        End Sub

        ''' <summary>Public rooms, and the rooms joined before that are still open.</summary>
        Private Async Sub SearchOnline()
            If _searching Then Return
            _searching = True
            _refresh.Enabled = False
            If _found.Count = 0 Then _empty.Text = "Looking for rooms..."
            Dim s As AppSettings = AppSettings.Current
            Dim recent As List(Of String) = s.RecentCodes.ToList()
            Try
                Dim pubTask As Task(Of List(Of RoomInfo)) = Task.Run(Function() RoomDirectory.FetchPublicAsync(s.SignalServer, CancellationToken.None))
                Dim recentTasks As List(Of Task(Of RoomInfo)) = recent.Select(Function(c) Task.Run(Function() RoomDirectory.CheckRecentAsync(s.SignalServer, c, CancellationToken.None))).ToList()
                ' public rooms that are gone disappear on refresh
                For Each k As String In _found.Where(Function(kv) kv.Value.Source <> RoomSource.Lan).Select(Function(kv) kv.Key).ToList()
                    _found.Remove(k)
                Next
                Try
                    For Each r As RoomInfo In Await pubTask
                        AddRoom(r, redraw:=False)
                    Next
                Catch ex As Exception
                    Log.Write("Public rooms could not be loaded", ex)
                End Try
                For Each t As Task(Of RoomInfo) In recentTasks
                    Try
                        Dim r As RoomInfo = Await t
                        If r IsNot Nothing Then AddRoom(r, redraw:=False)
                    Catch ex As Exception
                        Log.Write("Recent room check failed", ex)
                    End Try
                Next
            Finally
                _searching = False
                If Not IsDisposed Then
                    _refresh.Enabled = True
                    RefreshList()
                End If
            End Try
        End Sub

        ''' <summary>One entry per room: local network beats joined-before beats public (it has the addresses).</summary>
        Private Sub AddRoom(r As RoomInfo, Optional redraw As Boolean = True)
            If IsDisposed Then Return
            Dim old As RoomInfo = Nothing
            If _found.TryGetValue(r.Code, old) AndAlso old.Source < r.Source Then
                old.Seen = DateTime.UtcNow
                Return
            End If
            _found(r.Code) = r
            If redraw Then RefreshList()
        End Sub

        Private Sub PruneLan()
            Dim gone As List(Of String) = _found.Where(Function(kv) kv.Value.Source = RoomSource.Lan AndAlso (DateTime.UtcNow - kv.Value.Seen).TotalSeconds > 12).Select(Function(kv) kv.Key).ToList()
            If gone.Count = 0 Then Return
            For Each k As String In gone
                _found.Remove(k)
            Next
            RefreshList()
        End Sub

        Private Sub RefreshList()
            Dim selCode As String = If(_selected IsNot Nothing, _selected.Code, Nothing)
            Dim items As List(Of RoomInfo) = _found.Values.OrderBy(Function(r) r.Source).ThenByDescending(Function(r) r.People).ThenBy(Function(r) r.Name).ToList()
            _rooms.BeginUpdate()
            _rooms.Items.Clear()
            For Each r As RoomInfo In items
                _rooms.Items.Add(r)
                If r.Code = selCode Then _rooms.SelectedIndex = _rooms.Items.Count - 1
            Next
            _rooms.EndUpdate()
            _empty.Visible = (items.Count = 0)
            If items.Count = 0 AndAlso Not _searching Then
                _empty.Text = "No rooms found." & Environment.NewLine & "Rooms on your network and rooms you joined before show up here." &
                              Environment.NewLine & "Otherwise ask the host for the room code."
            End If
        End Sub

        Private Sub RoomPicked()
            Dim r As RoomInfo = TryCast(_rooms.SelectedItem, RoomInfo)
            If r Is Nothing Then Return
            _selected = r
            _code.Text = r.Code
            _selected = r                       ' TextChanged cleared it
            If r.Locked Then
                _password.Focus()
                ShowStatus("This room has a password: ask " & If(r.HostName <> "", r.HostName, "the host") & " for it.", False)
            Else
                _join.Focus()
                ShowStatus("", False)
            End If
        End Sub

        Private Async Sub JoinClicked(sender As Object, e As EventArgs)
            If _cts IsNot Nothing Then Return
            Dim code As String = Nothing
            Dim cands As List(Of String) = Nothing
            If Not RoomCode.ParseJoinText(_code.Text, code, cands) Then
                ShowStatus(If(_code.Text.Trim() = "", "Pick a room in the list, or type its code.", "That doesn't look like a room code. It has 8 letters and numbers, like K7PQ-2XMD."), True)
                _code.Focus()
                Return
            End If
            ' a room from the local list carries its addresses
            Dim joinText As String = _code.Text
            If _selected IsNot Nothing AndAlso _selected.Code = code AndAlso cands.Count = 0 Then joinText = _selected.JoinText()
            _cts = New CancellationTokenSource()
            _join.Enabled = False
            _code.Enabled = False
            _password.Enabled = False
            _rooms.Enabled = False
            _spinner.Visible = True
            Try
                Dim s As AppSettings = AppSettings.Current
                Dim opt As New JoinOptions With {.CodeOrInvite = joinText, .Password = _password.Text, .SignalServer = s.SignalServer}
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
                    _rooms.Enabled = True
                    _spinner.Visible = False
                    _status.Left = Body.Padding.Left
                End If
            End Try
        End Sub

        Private Sub ShowStatus(text As String, isError As Boolean)
            If IsDisposed Then Return
            _status.Text = text
            _status.ForeColor = If(isError, Theme.RedHover, Theme.Muted)
            _status.Left = If(_spinner.Visible, _spinner.Right + 10, Body.Padding.Left)
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            _cts?.Cancel()
            _pruneTimer.Stop()
            _lan.Dispose()
            MyBase.OnFormClosing(e)
        End Sub
    End Class

    ''' <summary>Rooms list: name, host, movie, people, where it was found, lock.</summary>
    Public Class RoomListBox
        Inherits ListBox

        Public Sub New()
            DrawMode = DrawMode.OwnerDrawFixed
            ItemHeight = 60
            BorderStyle = BorderStyle.FixedSingle
            BackColor = Theme.Surface
            ForeColor = Theme.Text
            IntegralHeight = False
        End Sub

        Protected Overrides Sub OnHandleCreated(e As EventArgs)
            MyBase.OnHandleCreated(e)
            ItemHeight = Theme.Px(Me, 60)
        End Sub

        Public Shared Function SourceText(s As RoomSource) As String
            Select Case s
                Case RoomSource.Lan : Return "On your network"
                Case RoomSource.Recent : Return "Joined before"
                Case Else : Return "Public"
            End Select
        End Function

        Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
            If e.Index < 0 OrElse e.Index >= Items.Count Then Return
            Dim r As RoomInfo = TryCast(Items(e.Index), RoomInfo)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim selected As Boolean = (e.State And DrawItemState.Selected) = DrawItemState.Selected
            Using b As New SolidBrush(If(selected, Color.FromArgb(28, 37, 64), BackColor))
                g.FillRectangle(b, e.Bounds)
            End Using
            If r Is Nothing Then Return
            Dim k As Func(Of Integer, Integer) = Function(v) Theme.Px(Me, v)
            Dim b0 As Rectangle = e.Bounds
            If selected Then
                Using bar As New SolidBrush(Theme.Accent)
                    g.FillRectangle(bar, b0.X, b0.Y, k(3), b0.Height)
                End Using
            End If
            ' icon: where it was found
            Dim circle As New Rectangle(b0.X + k(12), b0.Y + (b0.Height - k(36)) \ 2, k(36), k(36))
            Dim col As Color = If(r.Source = RoomSource.Lan, Theme.Green, If(r.Source = RoomSource.Recent, Theme.Accent, Color.FromArgb(124, 58, 237)))
            Using b As New SolidBrush(col)
                g.FillEllipse(b, circle)
            End Using
            Dim glyph As String = If(r.Source = RoomSource.Lan, ChrW(&HE701), If(r.Source = RoomSource.Recent, ChrW(&HE81C), ChrW(&HE774)))
            TextRenderer.DrawText(g, glyph, Theme.IconFont, circle, Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)

            Dim textLeft As Integer = b0.X + k(60)
            Dim badge As String = SourceText(r.Source)
            Dim badgeW As Integer = TextRenderer.MeasureText(badge, Theme.SmallFont).Width + k(14)
            Dim right As Integer = b0.Right - k(12)
            Dim title As String = If(r.Name <> "", r.Name, "Room " & r.Code)
            Dim lockW As Integer = If(r.Locked, k(22), 0)
            TextRenderer.DrawText(g, title, Theme.UiBold, New Rectangle(textLeft, b0.Y + k(9), right - badgeW - textLeft - lockW - k(8), k(22)), Theme.Text,
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            If r.Locked Then
                Dim tw As Integer = Math.Min(TextRenderer.MeasureText(title, Theme.UiBold).Width, right - badgeW - textLeft - lockW - k(8))
                TextRenderer.DrawText(g, ChrW(&HE72E), Theme.IconFont, New Rectangle(textLeft + tw + k(4), b0.Y + k(9), k(20), k(22)), Theme.Amber,
                                      TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            End If
            Dim parts As New List(Of String)
            If r.HostName <> "" Then parts.Add(r.HostName)
            If r.Title <> "" Then parts.Add(r.Title)
            If r.People > 0 Then parts.Add(r.People & If(r.People = 1, " person", " people"))
            parts.Add(If(r.Mode = RoomMode.Sync, "Sync", "Stream"))
            TextRenderer.DrawText(g, String.Join(" · ", parts), Theme.SmallFont, New Rectangle(textLeft, b0.Y + k(32), right - textLeft, k(18)), Theme.Muted,
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            ' where it was found
            Dim br As New Rectangle(right - badgeW, b0.Y + k(10), badgeW, k(20))
            Using p As GraphicsPath = Theme.RoundRect(br, k(10)), bb As New SolidBrush(Theme.Surface3)
                g.FillPath(bb, p)
            End Using
            TextRenderer.DrawText(g, badge, Theme.SmallFont, br, Theme.Muted, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
            Using pen As New Pen(Theme.Border)
                g.DrawLine(pen, textLeft, b0.Bottom - 1, b0.Right - k(12), b0.Bottom - 1)
            End Using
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

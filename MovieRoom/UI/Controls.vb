Option Strict On
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Text
Imports System.Windows.Forms

Namespace MovieRoom

    Public Enum ButtonStyle
        Primary
        Danger
        Neutral
        Ghost
    End Enum

    ''' <summary>Flat rounded button; Glyph (icon font) and/or text.</summary>
    Public Class FlatButton
        Inherits Control

        Private _hover As Boolean, _down As Boolean
        Public Property Kind As ButtonStyle = ButtonStyle.Neutral
        Public Property Glyph As String = ""
        Public Property Radius As Integer = 8
        ''' <summary>Shown highlighted (toggle buttons such as the mic while talking).</summary>
        Public Property Active As Boolean
        Public Property ActiveColor As Color = Theme.Accent
        Public Property BigGlyph As Boolean

        Public Event Pressed As EventHandler
        Public Event Released As EventHandler

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or
                     ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
            SetStyle(ControlStyles.Selectable, True)
            Cursor = Cursors.Hand
            BackColor = Color.Transparent
            ForeColor = Theme.Text
            Font = Theme.UiFont
            Size = New Size(110, 36)
        End Sub

        Protected Overrides Sub OnMouseEnter(e As EventArgs)
            _hover = True : Invalidate() : MyBase.OnMouseEnter(e)
        End Sub
        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            _hover = False : Invalidate() : MyBase.OnMouseLeave(e)
        End Sub
        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            If e.Button = MouseButtons.Left Then
                _down = True : Invalidate()
                RaiseEvent Pressed(Me, EventArgs.Empty)
            End If
            MyBase.OnMouseDown(e)
        End Sub
        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            If _down Then
                _down = False : Invalidate()
                RaiseEvent Released(Me, EventArgs.Empty)
            End If
            MyBase.OnMouseUp(e)
        End Sub
        Protected Overrides Sub OnEnabledChanged(e As EventArgs)
            Invalidate() : MyBase.OnEnabledChanged(e)
        End Sub
        Protected Overrides Sub OnTextChanged(e As EventArgs)
            Invalidate() : MyBase.OnTextChanged(e)
        End Sub
        Protected Overrides Sub OnKeyDown(e As KeyEventArgs)
            If e.KeyCode = Keys.Enter OrElse e.KeyCode = Keys.Space Then OnClick(EventArgs.Empty)
            MyBase.OnKeyDown(e)
        End Sub

        Public Sub PerformClick()
            If Enabled AndAlso Visible Then OnClick(EventArgs.Empty)
        End Sub
        Protected Overrides Sub OnGotFocus(e As EventArgs)
            Invalidate() : MyBase.OnGotFocus(e)
        End Sub
        Protected Overrides Sub OnLostFocus(e As EventArgs)
            Invalidate() : MyBase.OnLostFocus(e)
        End Sub

        Private Function FillColor() As Color
            Dim baseC As Color
            Select Case Kind
                Case ButtonStyle.Primary : baseC = If(_hover, Theme.AccentHover, Theme.Accent)
                Case ButtonStyle.Danger : baseC = If(_hover, Theme.RedHover, Theme.Red)
                Case ButtonStyle.Neutral : baseC = If(_hover, Theme.Surface3, Theme.Surface2)
                Case Else : baseC = If(_hover, Color.FromArgb(40, 255, 255, 255), Color.Transparent)
            End Select
            If Active Then baseC = ActiveColor
            If _down AndAlso baseC.A = 255 Then baseC = Theme.Blend(baseC, Color.Black, 0.15)
            If Not Enabled AndAlso baseC.A = 255 Then baseC = Theme.Blend(baseC, Theme.Surface, 0.55)
            Return baseC
        End Function

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit
            Dim r As New RectangleF(0.5F, 0.5F, Width - 1.0F, Height - 1.0F)
            Dim fill As Color = FillColor()
            Dim rad As Single = Theme.PxF(Me, Radius)
            If fill.A > 0 Then
                Using p As GraphicsPath = Theme.RoundRect(r, rad), b As New SolidBrush(fill)
                    g.FillPath(b, p)
                End Using
            End If
            If Focused AndAlso ShowFocusCues Then
                Using p As GraphicsPath = Theme.RoundRect(New RectangleF(1.5F, 1.5F, Width - 3.0F, Height - 3.0F), rad), pen As New Pen(Color.FromArgb(160, 255, 255, 255), 1.5F)
                    g.DrawPath(pen, p)
                End Using
            End If
            Dim fg As Color = If(Enabled, ForeColor, Theme.Muted)
            Dim gf As Font = If(BigGlyph, Theme.IconFontBig, Theme.IconFont)
            Dim flags As TextFormatFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis
            If Glyph <> "" AndAlso Text <> "" Then
                Dim measure As TextFormatFlags = TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine     ' no ellipsis: it would measure against an empty box
                Dim gs As Size = TextRenderer.MeasureText(g, Glyph, gf, Size.Empty, measure)
                Dim ts As Size = TextRenderer.MeasureText(g, Text, Font, Size.Empty, measure)
                Dim gap As Integer = Theme.Px(Me, 8)
                Dim total As Integer = gs.Width + gap + ts.Width
                Dim x As Integer = Math.Max(Theme.Px(Me, 6), (Width - total) \ 2)
                TextRenderer.DrawText(g, Glyph, gf, New Rectangle(x, 0, gs.Width, Height), fg, flags)
                TextRenderer.DrawText(g, Text, Font, New Rectangle(x + gs.Width + gap, 0, Width - x - gs.Width - gap - 2, Height), fg, flags)
            ElseIf Glyph <> "" Then
                TextRenderer.DrawText(g, Glyph, gf, ClientRectangle, fg, flags Or TextFormatFlags.HorizontalCenter)
            Else
                TextRenderer.DrawText(g, Text, Font, New Rectangle(Theme.Px(Me, 6), 0, Width - Theme.Px(Me, 12), Height), fg, flags Or TextFormatFlags.HorizontalCenter)
            End If
        End Sub
    End Class

    ''' <summary>Progress bar you can click and drag: shows what's played, what's cached, and the time under the mouse.</summary>
    Public Class SeekBar
        Inherits Control

        Private _duration As Double, _position As Double, _cached As Double
        Private _hoverX As Integer = -1
        Private _dragging As Boolean
        Private _dragValue As Double

        ''' <summary>Raised on release (seconds).</summary>
        Public Event SeekRequested(seconds As Double)

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
            BackColor = Color.Transparent
            Cursor = Cursors.Hand
            Height = 22
        End Sub

        Public Sub SetValues(duration As Double, position As Double, cached As Double)
            If Double.IsNaN(duration) OrElse duration < 0 Then duration = 0
            If Math.Abs(_duration - duration) < 0.01 AndAlso Math.Abs(_position - position) < 0.05 AndAlso Math.Abs(_cached - cached) < 0.5 Then Return
            _duration = duration : _position = position : _cached = cached
            Invalidate()
        End Sub

        Public ReadOnly Property IsDragging As Boolean
            Get
                Return _dragging
            End Get
        End Property

        Private Function TrackRect() As Rectangle
            Dim m As Integer = Theme.Px(Me, 6), h As Integer = Theme.Px(Me, 4)
            Return New Rectangle(m, Height \ 2 - h \ 2, Math.Max(1, Width - 2 * m), h)
        End Function

        Private Function ValueAt(x As Integer) As Double
            Dim t As Rectangle = TrackRect()
            Return Math.Max(0, Math.Min(1, (x - t.X) / CDbl(t.Width))) * _duration
        End Function

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            _hoverX = e.X
            If _dragging Then _dragValue = ValueAt(e.X)
            Invalidate()
            MyBase.OnMouseMove(e)
        End Sub
        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            _hoverX = -1 : Invalidate() : MyBase.OnMouseLeave(e)
        End Sub
        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            If e.Button = MouseButtons.Left AndAlso _duration > 0 Then
                _dragging = True
                _dragValue = ValueAt(e.X)
                Capture = True
                Invalidate()
            End If
            MyBase.OnMouseDown(e)
        End Sub
        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            If _dragging Then
                _dragging = False
                Capture = False
                _position = _dragValue
                Invalidate()
                RaiseEvent SeekRequested(_dragValue)
            End If
            MyBase.OnMouseUp(e)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim t As Rectangle = TrackRect()
            Dim hot As Boolean = _hoverX >= 0 OrElse _dragging
            If hot Then t.Inflate(0, 1)
            Using b As New SolidBrush(Color.FromArgb(70, 255, 255, 255))
                g.FillRectangle(b, t)
            End Using
            If _duration > 0 Then
                Dim pos As Double = If(_dragging, _dragValue, _position)
                Dim cw As Integer = CInt(t.Width * Math.Min(1, _cached / _duration))
                Using b As New SolidBrush(Color.FromArgb(110, 255, 255, 255))
                    g.FillRectangle(b, New Rectangle(t.X, t.Y, cw, t.Height))
                End Using
                Dim pw As Integer = CInt(t.Width * Math.Max(0, Math.Min(1, pos / _duration)))
                Using b As New SolidBrush(Theme.Red)
                    g.FillRectangle(b, New Rectangle(t.X, t.Y, pw, t.Height))
                    Dim d As Integer = Theme.Px(Me, 12)
                    If hot Then g.FillEllipse(b, t.X + pw - d \ 2, Height \ 2 - d \ 2, d, d)
                End Using
                If _hoverX >= 0 OrElse _dragging Then
                    Dim x As Integer = If(_dragging, t.X + pw, _hoverX)
                    Dim label As String = SyncMath.FormatTime(If(_dragging, _dragValue, ValueAt(_hoverX)))
                    Dim sz As Size = TextRenderer.MeasureText(label, Theme.SmallFont)
                    Dim lx As Integer = Math.Max(0, Math.Min(Width - sz.Width, x - sz.Width \ 2))
                    TextRenderer.DrawText(g, label, Theme.SmallFont, New Point(lx, -2), Color.White)
                End If
            End If
        End Sub
    End Class

    ''' <summary>Small horizontal slider (volume, subtitle size...).</summary>
    Public Class Slider
        Inherits Control

        Private _value As Integer
        Public Property Minimum As Integer = 0
        Public Property Maximum As Integer = 100
        Public Event ValueChanged As EventHandler

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
            BackColor = Color.Transparent
            Cursor = Cursors.Hand
            Size = New Size(90, 22)
        End Sub

        Public Property Value As Integer
            Get
                Return _value
            End Get
            Set(v As Integer)
                v = Math.Max(Minimum, Math.Min(Maximum, v))
                If v = _value Then Return
                _value = v
                Invalidate()
                RaiseEvent ValueChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Private Sub SetFromX(x As Integer)
            Dim m As Integer = Theme.Px(Me, 6)
            Dim f As Double = Math.Max(0, Math.Min(1, (x - m) / CDbl(Math.Max(1, Width - 2 * m))))
            Value = Minimum + CInt(Math.Round(f * (Maximum - Minimum)))
        End Sub

        Protected Overrides Sub OnMouseDown(e As MouseEventArgs)
            If e.Button = MouseButtons.Left Then Capture = True : SetFromX(e.X)
            MyBase.OnMouseDown(e)
        End Sub
        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            If Capture AndAlso e.Button = MouseButtons.Left Then SetFromX(e.X)
            MyBase.OnMouseMove(e)
        End Sub
        Protected Overrides Sub OnMouseUp(e As MouseEventArgs)
            Capture = False : MyBase.OnMouseUp(e)
        End Sub
        Protected Overrides Sub OnMouseWheel(e As MouseEventArgs)
            Value += If(e.Delta > 0, 5, -5) * Math.Max(1, (Maximum - Minimum) \ 100)
            MyBase.OnMouseWheel(e)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim m As Integer = Theme.Px(Me, 6), th As Integer = Theme.Px(Me, 4), d As Integer = Theme.Px(Me, 12)
            Dim t As New Rectangle(m, Height \ 2 - th \ 2, Width - 2 * m, th)
            Using b As New SolidBrush(Color.FromArgb(70, 255, 255, 255))
                g.FillRectangle(b, t)
            End Using
            Dim f As Double = If(Maximum > Minimum, (_value - Minimum) / CDbl(Maximum - Minimum), 0)
            Dim w As Integer = CInt(t.Width * f)
            Using b As New SolidBrush(Color.White)
                g.FillRectangle(b, New Rectangle(t.X, t.Y, w, t.Height))
                g.FillEllipse(b, t.X + w - d \ 2, Height \ 2 - d \ 2, d, d)
            End Using
        End Sub
    End Class

    ''' <summary>Row of tabs (People / Chat / Playlist) with an unread dot.</summary>
    Public Class TabStrip
        Inherits Control

        Private ReadOnly _tabs As New List(Of (Glyph As String, Text As String))
        Private ReadOnly _badges As New List(Of Boolean)
        Private _selected As Integer
        Private _hover As Integer = -1
        Public Event SelectedChanged As EventHandler

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            BackColor = Theme.Surface
            Height = 42
            Cursor = Cursors.Hand
        End Sub

        Public Sub AddTab(glyph As String, text As String)
            _tabs.Add((glyph, text))
            _badges.Add(False)
            Invalidate()
        End Sub

        Public Sub SetTabText(i As Integer, text As String)
            _tabs(i) = (_tabs(i).Glyph, text)
            Invalidate()
        End Sub

        Public Sub SetBadge(i As Integer, v As Boolean)
            If _badges(i) = v Then Return
            _badges(i) = v
            Invalidate()
        End Sub

        Public Property SelectedIndex As Integer
            Get
                Return _selected
            End Get
            Set(v As Integer)
                If v = _selected Then Return
                _selected = v
                _badges(v) = False
                Invalidate()
                RaiseEvent SelectedChanged(Me, EventArgs.Empty)
            End Set
        End Property

        Private Function TabAt(x As Integer) As Integer
            If _tabs.Count = 0 Then Return -1
            Return Math.Min(_tabs.Count - 1, x * _tabs.Count \ Math.Max(1, Width))
        End Function

        Protected Overrides Sub OnMouseMove(e As MouseEventArgs)
            Dim h As Integer = TabAt(e.X)
            If h <> _hover Then _hover = h : Invalidate()
            MyBase.OnMouseMove(e)
        End Sub
        Protected Overrides Sub OnMouseLeave(e As EventArgs)
            _hover = -1 : Invalidate() : MyBase.OnMouseLeave(e)
        End Sub
        Protected Overrides Sub OnMouseClick(e As MouseEventArgs)
            Dim i As Integer = TabAt(e.X)
            If i >= 0 Then SelectedIndex = i
            MyBase.OnMouseClick(e)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(BackColor)
            If _tabs.Count = 0 Then Return
            Dim w As Integer = Width \ _tabs.Count
            For i As Integer = 0 To _tabs.Count - 1
                Dim r As New Rectangle(i * w, 0, If(i = _tabs.Count - 1, Width - i * w, w), Height)
                Dim sel As Boolean = (i = _selected)
                If i = _hover AndAlso Not sel Then
                    Using b As New SolidBrush(Theme.Surface2)
                        g.FillRectangle(b, r)
                    End Using
                End If
                Dim fg As Color = If(sel, Theme.Text, Theme.Muted)
                Dim flags As TextFormatFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine
                Dim gs As Size = TextRenderer.MeasureText(_tabs(i).Glyph, Theme.IconFont, Size.Empty, flags)
                Dim ts As Size = TextRenderer.MeasureText(_tabs(i).Text, Theme.UiFont, Size.Empty, flags)
                Dim gap As Integer = Theme.Px(Me, 6)
                Dim x As Integer = r.X + Math.Max(4, (r.Width - gs.Width - gap - ts.Width) \ 2)
                TextRenderer.DrawText(g, _tabs(i).Glyph, Theme.IconFont, New Rectangle(x, 0, gs.Width, Height), fg, flags)
                TextRenderer.DrawText(g, _tabs(i).Text, Theme.UiFont, New Rectangle(x + gs.Width + gap, 0, ts.Width + 2, Height), fg, flags)
                If sel Then
                    Using b As New SolidBrush(Theme.Red)
                        g.FillRectangle(b, New Rectangle(r.X + Theme.Px(Me, 14), Height - Theme.Px(Me, 3), r.Width - Theme.Px(Me, 28), Theme.Px(Me, 3)))
                    End Using
                End If
                If _badges(i) AndAlso Not sel Then
                    Dim d As Integer = Theme.Px(Me, 7)
                    Using b As New SolidBrush(Theme.Red)
                        g.FillEllipse(b, x + gs.Width + gap + ts.Width + Theme.Px(Me, 3), Height \ 2 - Theme.Px(Me, 9), d, d)
                    End Using
                End If
            Next
            Using p As New Pen(Theme.Border)
                g.DrawLine(p, 0, Height - 1, Width, Height - 1)
            End Using
        End Sub
    End Class

    ''' <summary>The people in the room: name, host crown, status and a ring while they talk.</summary>
    Public Class MemberList
        Inherits ListBox

        Public Property MyId As Integer = -1

        Protected Overrides Sub OnHandleCreated(e As EventArgs)
            MyBase.OnHandleCreated(e)
            ItemHeight = Theme.Px(Me, 48)
        End Sub

        Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
            MyBase.OnDpiChangedAfterParent(e)
            ItemHeight = Theme.Px(Me, 48)
        End Sub

        Public Sub New()
            DrawMode = DrawMode.OwnerDrawFixed
            ItemHeight = 48
            BorderStyle = BorderStyle.None
            BackColor = Theme.Surface
            ForeColor = Theme.Text
            IntegralHeight = False
            SetStyle(ControlStyles.OptimizedDoubleBuffer, True)
        End Sub

        Public Shared Function StatusOf(m As Member, room As RoomState) As (Text As String, Col As Color)
            If room.Mode = RoomMode.Sync AndAlso Not m.HasFile Then Return ("needs to pick the file", Theme.Amber)
            If m.Buffering Then Return ("loading...", Theme.Amber)
            If room.ReadyCheck Then Return If(m.Ready, ("ready", Theme.Green), ("not ready yet", Theme.Muted))
            Return ("watching", Theme.Green)
        End Function

        Public Property Room As RoomState

        Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
            If e.Index < 0 OrElse e.Index >= Items.Count Then Return
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit
            Using b As New SolidBrush(BackColor)
                g.FillRectangle(b, e.Bounds)
            End Using
            Dim m As Member = TryCast(Items(e.Index), Member)
            If m Is Nothing OrElse Room Is Nothing Then Return
            Dim r As Rectangle = e.Bounds
            Dim k As Func(Of Integer, Integer) = Function(v) Theme.Px(Me, v)
            ' avatar circle with the first letter, ring while talking
            Dim av As New Rectangle(r.X + k(12), r.Y + k(8), k(32), k(32))
            Dim hue As Color = AvatarColor(m.Name)
            Using b As New SolidBrush(hue)
                g.FillEllipse(b, av)
            End Using
            If m.SpeakingUntil > DateTime.UtcNow Then
                Using p As New Pen(Theme.Green, 2.5F)
                    g.DrawEllipse(p, Rectangle.Inflate(av, 2, 2))
                End Using
            End If
            Dim letter As String = If(m.Name.Length > 0, m.Name.Substring(0, 1).ToUpperInvariant(), "?")
            TextRenderer.DrawText(g, letter, Theme.UiBold, av, Color.White, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
            Dim name As String = m.Name & If(m.Id = MyId, " (you)", "")
            TextRenderer.DrawText(g, name, Theme.UiBold, New Rectangle(r.X + k(54), r.Y + k(5), r.Width - k(90), k(22)), Theme.Text, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            Dim st = StatusOf(m, Room)
            Using b As New SolidBrush(st.Col)
                g.FillEllipse(b, r.X + k(55), r.Y + k(31), k(7), k(7))
            End Using
            TextRenderer.DrawText(g, If(m.IsHost, "host · ", "") & st.Text, Theme.SmallFont, New Rectangle(r.X + k(66), r.Y + k(25), r.Width - k(80), k(18)), Theme.Muted, TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            If m.IsHost Then
                ' small crown
                Dim cx As Integer = r.Right - k(28), cy As Integer = r.Y + k(16)
                Dim pts As Point() = {New Point(cx, cy + k(12)), New Point(cx, cy + k(2)), New Point(cx + k(5), cy + k(7)), New Point(cx + k(9), cy), New Point(cx + k(13), cy + k(7)), New Point(cx + k(18), cy + k(2)), New Point(cx + k(18), cy + k(12))}
                Using b As New SolidBrush(Theme.Amber)
                    g.FillPolygon(b, pts)
                End Using
            End If
        End Sub

        Public Shared Function AvatarColor(name As String) As Color
            Dim palette As Color() = {Color.FromArgb(37, 99, 235), Color.FromArgb(124, 58, 237), Color.FromArgb(219, 39, 119), Color.FromArgb(234, 88, 12),
                                      Color.FromArgb(5, 150, 105), Color.FromArgb(8, 145, 178), Color.FromArgb(202, 138, 4), Color.FromArgb(220, 38, 38)}
            Dim h As Long = 0
            For Each c As Char In If(name, "")
                h = (h * 31 + AscW(c)) And &H7FFFFFFFL       ' Long: Integer would overflow for names of 7+ letters
            Next
            Return palette(CInt(h Mod palette.Length))
        End Function
    End Class

    ''' <summary>Check box drawn in the app's colours (the standard flat one shows a white tick on a white box).</summary>
    Public Class DarkCheck
        Inherits CheckBox

        Public Sub New()
            SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            ForeColor = Theme.Text
            Font = Theme.UiFont
            AutoSize = True
            Cursor = Cursors.Hand
        End Sub

        Public Overrides Function GetPreferredSize(proposedSize As Size) As Size
            Dim ts As Size = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine)
            Return New Size(Theme.Px(Me, 28) + ts.Width + Theme.Px(Me, 4), Math.Max(Theme.Px(Me, 24), ts.Height + Theme.Px(Me, 6)))
        End Function

        Protected Overrides Sub OnTextChanged(e As EventArgs)
            MyBase.OnTextChanged(e)
            If AutoSize Then Size = GetPreferredSize(Size.Empty)
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.Clear(If(Parent IsNot Nothing, Parent.BackColor, Theme.Bg))
            Dim box As Integer = Theme.Px(Me, 18)
            Dim r As New RectangleF(1.5F, (Height - box) / 2.0F, box, box)
            Using p As GraphicsPath = Theme.RoundRect(r, Theme.PxF(Me, 4))
                If Checked Then
                    Using b As New SolidBrush(If(Enabled, Theme.Accent, Theme.Surface3))
                        g.FillPath(b, p)
                    End Using
                Else
                    Using b As New SolidBrush(Theme.Surface2)
                        g.FillPath(b, p)
                    End Using
                    Using pen As New Pen(If(Focused, Theme.Text, Theme.Muted), 1.5F)
                        g.DrawPath(pen, p)
                    End Using
                End If
            End Using
            If Checked Then
                Dim k As Single = box / 18.0F
                Using pen As New Pen(Color.White, 2.2F * k) With {.StartCap = LineCap.Round, .EndCap = LineCap.Round, .LineJoin = LineJoin.Round}
                    g.DrawLines(pen, {New PointF(r.X + 4.5F * k, r.Y + 9.5F * k), New PointF(r.X + 7.8F * k, r.Y + 12.8F * k), New PointF(r.X + 13.5F * k, r.Y + 5.5F * k)})
                End Using
            End If
            Dim tr As New Rectangle(Theme.Px(Me, 28), 0, Width - Theme.Px(Me, 28), Height)
            TextRenderer.DrawText(g, Text, Font, tr, If(Enabled, ForeColor, Theme.Muted), TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine)
        End Sub
    End Class

    ''' <summary>Panel with rounded corners and an optional border (cards on the start screen).</summary>
    Public Class Card
        Inherits Panel

        Public Property Radius As Integer = 14
        Public Property Fill As Color = Theme.Surface

        Public Sub New()
            SetStyle(ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw Or ControlStyles.SupportsTransparentBackColor, True)
            BackColor = Color.Transparent
        End Sub

        Protected Overrides Sub OnPaint(e As PaintEventArgs)
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias
            Using p As GraphicsPath = Theme.RoundRect(New RectangleF(0.5F, 0.5F, Width - 1.0F, Height - 1.0F), Theme.PxF(Me, Radius))
                Using b As New SolidBrush(Fill)
                    e.Graphics.FillPath(b, p)
                End Using
                Using pen As New Pen(Theme.Border)
                    e.Graphics.DrawPath(pen, p)
                End Using
            End Using
        End Sub
    End Class

End Namespace

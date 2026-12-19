Option Strict On
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Drawing.Imaging
Imports System.Drawing.Text
Imports System.Runtime.InteropServices
Imports System.Windows.Forms

Namespace MovieRoom

    ''' <summary>
    ''' A see-through, click-through layer over the video: floating reactions, chat and activity messages, and a banner
    ''' ("Waiting for Maria..."). It is a separate per-pixel-alpha window because mpv draws the video in its own window.
    ''' </summary>
    Public Class OverlayForm
        Inherits Form

        Private Class Floater
            Public Emoji As String
            Public Name As String
            Public Start As Long
            Public X As Single
            Public Wobble As Single
            Public Col As Color
        End Class

        Private Class Toast
            Public Who As String
            Public Text As String
            Public Start As Long
            Public Col As Color
        End Class

        Private ReadOnly _floaters As New List(Of Floater)
        Private ReadOnly _toasts As New List(Of Toast)
        Private ReadOnly _timer As New Timer() With {.Interval = 33}
        Private ReadOnly _rnd As New Random()
        Private _banner As String = ""
        Private _hasContent As Boolean
        Private _w As Integer, _h As Integer      ' size being drawn

        Public Const FloatMs As Integer = 3200
        Public Const ToastMs As Integer = 7000

        Public Sub New()
            FormBorderStyle = FormBorderStyle.None
            ShowInTaskbar = False
            StartPosition = FormStartPosition.Manual
            AddHandler _timer.Tick, Sub(s, e) Render()
        End Sub

        Protected Overrides ReadOnly Property CreateParams As CreateParams
            Get
                Dim cp As CreateParams = MyBase.CreateParams
                cp.ExStyle = cp.ExStyle Or &H80000 Or &H20 Or &H8000000 Or &H80    ' LAYERED | TRANSPARENT | NOACTIVATE | TOOLWINDOW
                Return cp
            End Get
        End Property

        Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
            Get
                Return True
            End Get
        End Property

        Public Shared Function ReactionColor(e As String) As Color
            Select Case Array.IndexOf(Room.Reactions, e)
                Case 0 : Return Color.FromArgb(239, 68, 68)
                Case 1 : Return Color.FromArgb(234, 179, 8)
                Case 2 : Return Color.FromArgb(59, 130, 246)
                Case 3 : Return Color.FromArgb(34, 197, 94)
                Case 4 : Return Color.FromArgb(249, 115, 22)
                Case Else : Return Color.FromArgb(139, 92, 246)
            End Select
        End Function

        Public Sub AddReaction(name As String, emoji As String)
            _floaters.Add(New Floater With {.Emoji = emoji, .Name = name, .Start = Room.LocalMs(), .X = 0.62F + CSng(_rnd.NextDouble()) * 0.3F,
                                            .Wobble = CSng(_rnd.NextDouble() * Math.PI * 2), .Col = ReactionColor(emoji)})
            If _floaters.Count > 30 Then _floaters.RemoveAt(0)
            Kick()
        End Sub

        Public Sub AddToast(who As String, text As String, Optional col As Color = Nothing)
            _toasts.Add(New Toast With {.Who = who, .Text = text, .Start = Room.LocalMs(), .Col = If(col.IsEmpty, Theme.Accent, col)})
            While _toasts.Count > 4
                _toasts.RemoveAt(0)
            End While
            Kick()
        End Sub

        Public Property Banner As String
            Get
                Return _banner
            End Get
            Set(v As String)
                v = If(v, "")
                If v = _banner Then Return
                _banner = v
                Kick()
            End Set
        End Property

        Private Sub Kick()
            If Not _timer.Enabled Then _timer.Start()
            Render()
        End Sub

        Public Sub FollowBounds(screenRect As Rectangle)
            If Bounds <> screenRect AndAlso screenRect.Width > 0 AndAlso screenRect.Height > 0 Then
                Bounds = screenRect
                If IsHandleCreated Then Render()
            End If
        End Sub

        Private Sub Render()
            If Not IsHandleCreated OrElse Width < 10 OrElse Height < 10 Then Return
            Dim now As Long = Room.LocalMs()
            _floaters.RemoveAll(Function(f) now - f.Start > FloatMs)
            _toasts.RemoveAll(Function(t) now - t.Start > ToastMs)
            Dim content As Boolean = _floaters.Count > 0 OrElse _toasts.Count > 0 OrElse _banner <> ""
            If Not content AndAlso Not _hasContent Then
                _timer.Stop()
                Return
            End If
            _hasContent = content
            If _floaters.Count = 0 AndAlso _toasts.Count = 0 Then _timer.Stop()

            Dim scale As Single = DeviceDpi / 96.0F
            _w = CInt(Width / scale) : _h = CInt(Height / scale)
            Using bmp As New Bitmap(Width, Height, PixelFormat.Format32bppPArgb)
                Using g As Graphics = Graphics.FromImage(bmp)
                    g.Clear(Color.Transparent)
                    g.PageUnit = GraphicsUnit.Pixel
                    g.ScaleTransform(scale, scale)
                    g.SmoothingMode = SmoothingMode.AntiAlias
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit
                    DrawBanner(g)
                    DrawToasts(g, now)
                    DrawFloaters(g, now)
                End Using
                Push(bmp)
            End Using
        End Sub

        Private Sub DrawBanner(g As Graphics)
            If _banner = "" Then Return
            Using f As New Font("Segoe UI Semibold", 12.0F)
                Dim sz As SizeF = g.MeasureString(_banner, f)
                Dim r As New RectangleF((_w - sz.Width) / 2 - 16, 18, sz.Width + 32, sz.Height + 12)
                Using p As GraphicsPath = Theme.RoundRect(r, r.Height / 2), b As New SolidBrush(Color.FromArgb(200, 15, 17, 24))
                    g.FillPath(b, p)
                End Using
                Using b As New SolidBrush(Color.White)
                    g.DrawString(_banner, f, b, r.X + 16, r.Y + 6)
                End Using
            End Using
        End Sub

        Private Sub DrawToasts(g As Graphics, now As Long)
            Dim y As Single = _h - 96
            Using nameFont As New Font("Segoe UI Semibold", 10.0F), textFont As New Font("Segoe UI", 10.0F)
                For i As Integer = _toasts.Count - 1 To 0 Step -1
                    Dim t As Toast = _toasts(i)
                    Dim age As Long = now - t.Start
                    Dim alpha As Double = If(age > ToastMs - 800, (ToastMs - age) / 800.0, 1.0)
                    alpha = Math.Max(0, Math.Min(1, alpha))
                    Dim maxW As Single = Math.Min(460, _w * 0.55F)
                    Dim who As String = If(String.IsNullOrEmpty(t.Who), "", t.Who & "  ")
                    Dim whoW As Single = If(who = "", 0, g.MeasureString(who, nameFont).Width)
                    Dim textSz As SizeF = g.MeasureString(t.Text, textFont, CInt(maxW - whoW - 28))
                    Dim h As Single = Math.Max(30, textSz.Height + 12)
                    y -= h + 6
                    If y < 60 Then Exit For
                    Dim r As New RectangleF(16, y, whoW + textSz.Width + 28, h)
                    Using p As GraphicsPath = Theme.RoundRect(r, 10), b As New SolidBrush(Color.FromArgb(CInt(190 * alpha), 15, 17, 24))
                        g.FillPath(b, p)
                    End Using
                    Using bar As New SolidBrush(Color.FromArgb(CInt(255 * alpha), t.Col))
                        g.FillRectangle(bar, r.X, r.Y + 6, 3, r.Height - 12)
                    End Using
                    If who <> "" Then
                        Using b As New SolidBrush(Color.FromArgb(CInt(255 * alpha), Theme.Blend(t.Col, Color.White, 0.35)))
                            g.DrawString(who, nameFont, b, r.X + 12, r.Y + 6)
                        End Using
                    End If
                    Using b As New SolidBrush(Color.FromArgb(CInt(255 * alpha), Color.White))
                        g.DrawString(t.Text, textFont, b, New RectangleF(r.X + 12 + whoW, r.Y + 6, textSz.Width + 4, textSz.Height + 2))
                    End Using
                Next
            End Using
        End Sub

        Private Sub DrawFloaters(g As Graphics, now As Long)
            Using emojiFont As New Font("Segoe UI Emoji", 20.0F), nameFont As New Font("Segoe UI Semibold", 8.5F)
                For Each f As Floater In _floaters
                    Dim t As Double = (now - f.Start) / CDbl(FloatMs)
                    Dim alpha As Double = If(t < 0.1, t / 0.1, If(t > 0.7, (1 - t) / 0.3, 1.0))
                    alpha = Math.Max(0, Math.Min(1, alpha))
                    Dim x As Single = CSng(f.X * _w + Math.Sin(f.Wobble + t * 6) * 18)
                    Dim y As Single = CSng(_h - 90 - t * (_h * 0.55))
                    Dim size As Single = CSng(44 + 10 * Math.Min(1, t * 5))
                    Dim r As New RectangleF(x - size / 2, y - size / 2, size, size)
                    Using b As New SolidBrush(Color.FromArgb(CInt(235 * alpha), f.Col))
                        g.FillEllipse(b, r)
                    End Using
                    Using sf As New StringFormat() With {.Alignment = StringAlignment.Center, .LineAlignment = StringAlignment.Center}
                        Using b As New SolidBrush(Color.FromArgb(CInt(255 * alpha), Color.White))
                            g.DrawString(f.Emoji, emojiFont, b, New RectangleF(r.X, r.Y + 2, r.Width, r.Height), sf)
                        End Using
                        Using b As New SolidBrush(Color.FromArgb(CInt(230 * alpha), Color.White))
                            g.DrawString(f.Name, nameFont, b, New RectangleF(r.X - 40, r.Bottom + 2, r.Width + 80, 18), sf)
                        End Using
                    End Using
                Next
            End Using
        End Sub

        ' ---------- per-pixel alpha ----------

        <StructLayout(LayoutKind.Sequential)>
        Private Structure BLENDFUNCTION
            Public BlendOp As Byte, BlendFlags As Byte, SourceConstantAlpha As Byte, AlphaFormat As Byte
        End Structure
        <StructLayout(LayoutKind.Sequential)>
        Private Structure PT
            Public X As Integer, Y As Integer
        End Structure
        <StructLayout(LayoutKind.Sequential)>
        Private Structure SZ
            Public W As Integer, H As Integer
        End Structure

        <DllImport("user32.dll", SetLastError:=True)>
        Private Shared Function UpdateLayeredWindow(hwnd As IntPtr, hdcDst As IntPtr, ByRef pptDst As PT, ByRef psize As SZ, hdcSrc As IntPtr, ByRef pprSrc As PT, crKey As Integer, ByRef pblend As BLENDFUNCTION, dwFlags As Integer) As Boolean
        End Function
        <DllImport("user32.dll")>
        Private Shared Function GetDC(hwnd As IntPtr) As IntPtr
        End Function
        <DllImport("user32.dll")>
        Private Shared Function ReleaseDC(hwnd As IntPtr, hdc As IntPtr) As Integer
        End Function
        <DllImport("gdi32.dll")>
        Private Shared Function CreateCompatibleDC(hdc As IntPtr) As IntPtr
        End Function
        <DllImport("gdi32.dll")>
        Private Shared Function DeleteDC(hdc As IntPtr) As Boolean
        End Function
        <DllImport("gdi32.dll")>
        Private Shared Function SelectObject(hdc As IntPtr, obj As IntPtr) As IntPtr
        End Function
        <DllImport("gdi32.dll")>
        Private Shared Function DeleteObject(obj As IntPtr) As Boolean
        End Function

        Private Sub Push(bmp As Bitmap)
            Dim screenDc As IntPtr = GetDC(IntPtr.Zero)
            Dim memDc As IntPtr = CreateCompatibleDC(screenDc)
            Dim hBmp As IntPtr = IntPtr.Zero, oldBmp As IntPtr = IntPtr.Zero
            Try
                hBmp = bmp.GetHbitmap(Color.FromArgb(0))
                oldBmp = SelectObject(memDc, hBmp)
                Dim size As New SZ With {.W = bmp.Width, .H = bmp.Height}
                Dim src As New PT With {.X = 0, .Y = 0}
                Dim dst As New PT With {.X = Left, .Y = Top}
                Dim blend As New BLENDFUNCTION With {.BlendOp = 0, .BlendFlags = 0, .SourceConstantAlpha = 255, .AlphaFormat = 1}
                UpdateLayeredWindow(Handle, screenDc, dst, size, memDc, src, 0, blend, 2)
            Finally
                ReleaseDC(IntPtr.Zero, screenDc)
                If hBmp <> IntPtr.Zero Then
                    SelectObject(memDc, oldBmp)
                    DeleteObject(hBmp)
                End If
                DeleteDC(memDc)
            End Try
        End Sub

        ''' <summary>For the GUI check: draws what the overlay would show onto a picture of the video area.</summary>
        Public Sub RenderInto(g As Graphics, area As Rectangle)
            Dim now As Long = Room.LocalMs()
            Dim state As GraphicsState = g.Save()
            g.TranslateTransform(area.X, area.Y)
            _w = area.Width : _h = area.Height
            g.SmoothingMode = SmoothingMode.AntiAlias
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit
            DrawBanner(g)
            DrawToasts(g, now)
            DrawFloaters(g, now)
            g.Restore(state)
        End Sub
    End Class

End Namespace

Option Strict On
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Threading
Imports System.Windows.Forms

Namespace MovieRoom

    ''' <summary>List of signalling servers: name, address and an "In use" badge.</summary>
    Public Class ServerListBox
        Inherits ListBox

        Public Property InUse As String = ""

        Public Sub New()
            DrawMode = DrawMode.OwnerDrawFixed
            ItemHeight = 52
            BorderStyle = BorderStyle.FixedSingle
            BackColor = Theme.Surface
            ForeColor = Theme.Text
            IntegralHeight = False
        End Sub

        Protected Overrides Sub OnHandleCreated(e As EventArgs)
            MyBase.OnHandleCreated(e)
            ItemHeight = Theme.Px(Me, 52)
        End Sub

        Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
            If e.Index < 0 OrElse e.Index >= Items.Count Then Return
            Dim s As SignalServerEntry = TryCast(Items(e.Index), SignalServerEntry)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim selected As Boolean = (e.State And DrawItemState.Selected) = DrawItemState.Selected
            Using b As New SolidBrush(If(selected, Color.FromArgb(28, 37, 64), BackColor))
                g.FillRectangle(b, e.Bounds)
            End Using
            If s Is Nothing Then Return
            Dim k As Func(Of Integer, Integer) = Function(v) Theme.Px(Me, v)
            Dim r As Rectangle = e.Bounds
            If selected Then
                Using bar As New SolidBrush(Theme.Accent)
                    g.FillRectangle(bar, r.X, r.Y, k(3), r.Height)
                End Using
            End If
            Dim used As Boolean = Signaling.SameServer(s.Url, InUse)
            Dim right As Integer = r.Right - k(12)
            If used Then
                Dim badge As String = "In use"
                Dim bw As Integer = TextRenderer.MeasureText(badge, Theme.SmallFont).Width + k(14)
                Dim br As New Rectangle(right - bw, r.Y + (r.Height - k(22)) \ 2, bw, k(22))
                Using path As GraphicsPath = RoundRect(br, k(11))
                    Using b As New SolidBrush(Color.FromArgb(22, 101, 52))
                        g.FillPath(b, path)
                    End Using
                End Using
                TextRenderer.DrawText(g, badge, Theme.SmallFont, br, Color.FromArgb(220, 252, 231), TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding)
                right = br.X - k(10)
            End If
            Dim left As Integer = r.X + k(16)
            TextRenderer.DrawText(g, s.Name, Theme.UiBold, New Rectangle(left, r.Y + k(7), right - left, k(22)), Theme.Text,
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            TextRenderer.DrawText(g, s.Url, Theme.SmallFont, New Rectangle(left, r.Y + k(28), right - left, k(18)), Theme.Muted,
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            Using p As New Pen(Theme.Border)
                g.DrawLine(p, r.X, r.Bottom - 1, r.Right, r.Bottom - 1)
            End Using
        End Sub

        Private Shared Function RoundRect(r As Rectangle, radius As Integer) As GraphicsPath
            Dim d As Integer = radius * 2
            Dim p As New GraphicsPath()
            p.AddArc(r.X, r.Y, d, d, 180, 90)
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90)
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90)
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90)
            p.CloseFigure()
            Return p
        End Function
    End Class

    ''' <summary>Add, edit, remove, test and choose signalling servers. Works on a copy; read Servers/Chosen after OK.</summary>
    Public Class ServersDialog
        Inherits DialogBase

        Private ReadOnly _list As New ServerListBox()
        Private ReadOnly _status As Label
        Private ReadOnly _servers As List(Of SignalServerEntry)
        Private _testCts As CancellationTokenSource

        Public ReadOnly Property Servers As List(Of SignalServerEntry)
            Get
                Return _servers
            End Get
        End Property

        Public ReadOnly Property Chosen As String
            Get
                Return _list.InUse
            End Get
        End Property

        Public Sub New(servers As IEnumerable(Of SignalServerEntry), chosen As String)
            MyBase.New("Signalling servers", 600, 500)
            _servers = New List(Of SignalServerEntry)
            For Each s As SignalServerEntry In servers
                _servers.Add(s.Copy())
            Next
            _list.InUse = chosen
            Dim info As Label = Theme.MakeLabel("Used only to swap addresses when someone joins; the movie, chat and voice never go through it. " &
                                                "Everyone in a room must use the same server.", True, Theme.SmallFont)
            info.MaximumSize = New Size(ContentWidth, 0)
            Place(info, 0, 0)
            Place(_list, 0, 44, ContentWidth)
            _list.Height = 220

            Dim add As New FlatButton() With {.Text = "Add", .Glyph = Theme.IcoAdd, .Kind = ButtonStyle.Neutral, .Size = New Size(92, 34)}
            Dim edit As New FlatButton() With {.Text = "Edit", .Glyph = Theme.IcoSettings, .Kind = ButtonStyle.Neutral, .Size = New Size(92, 34)}
            Dim remove As New FlatButton() With {.Text = "Remove", .Glyph = Theme.IcoDelete, .Kind = ButtonStyle.Neutral, .Size = New Size(110, 34)}
            Dim test As New FlatButton() With {.Text = "Test", .Glyph = Theme.IcoLink, .Kind = ButtonStyle.Neutral, .Size = New Size(92, 34)}
            Dim use As New FlatButton() With {.Text = "Use this", .Glyph = Theme.IcoCheck, .Kind = ButtonStyle.Primary, .Size = New Size(124, 34)}
            Place(add, 0, 276)
            Place(edit, 100, 276)
            Place(remove, 200, 276)
            Place(test, 318, 276)
            Place(use, ContentWidth - 124, 276)
            _status = Theme.MakeLabel("Select a server, then Test or Use this. Double-click also uses it.", True, Theme.SmallFont)
            _status.MaximumSize = New Size(ContentWidth, 0)
            Place(_status, 0, 322)

            AddHandler add.Click, Sub(sender, e)
                                      Using d As New ServerEditDialog("Add server", "", "")
                                          If d.ShowDialog(Me) <> DialogResult.OK Then Return
                                          Dim existing As SignalServerEntry = _servers.Find(Function(x) Signaling.SameServer(x.Url, d.Url))
                                          If existing IsNot Nothing Then
                                              existing.Name = d.ServerName
                                          Else
                                              existing = New SignalServerEntry With {.Name = d.ServerName, .Url = d.Url}
                                              _servers.Add(existing)
                                          End If
                                          RefreshList(existing)
                                          SetStatus("Added. Press Use this to start using it.", Theme.Muted)
                                      End Using
                                  End Sub
            AddHandler edit.Click, Sub(sender, e) EditSelected()
            AddHandler _list.DoubleClick, Sub(sender, e) UseSelected()
            AddHandler use.Click, Sub(sender, e) UseSelected()
            AddHandler remove.Click, Sub(sender, e)
                                         Dim s As SignalServerEntry = Selected()
                                         If s Is Nothing Then Return
                                         If _servers.Count <= 1 Then
                                             SetStatus("Keep at least one server.", Theme.Amber)
                                             Return
                                         End If
                                         _servers.Remove(s)
                                         If Signaling.SameServer(s.Url, _list.InUse) Then _list.InUse = _servers(0).Url
                                         RefreshList(Nothing)
                                         SetStatus("Removed """ & s.Name & """.", Theme.Muted)
                                     End Sub
            AddHandler test.Click, Async Sub(sender, e)
                                       Dim s As SignalServerEntry = Selected()
                                       If s Is Nothing Then Return
                                       _testCts?.Cancel()
                                       _testCts = New CancellationTokenSource()
                                       Dim ct As CancellationToken = _testCts.Token
                                       SetStatus("Testing " & s.Url & " ...", Theme.Muted)
                                       Dim err As String = Await Signaling.TestServerAsync(s.Url, ct)
                                       If ct.IsCancellationRequested OrElse IsDisposed Then Return
                                       If err Is Nothing Then
                                           SetStatus("""" & s.Name & """ works.", Theme.Green)
                                       Else
                                           SetStatus("""" & s.Name & """: " & err, Theme.Red)
                                       End If
                                   End Sub

            Dim ok As FlatButton = AddButton("Done", ButtonStyle.Primary)
            Dim cancel As FlatButton = AddButton("Cancel", ButtonStyle.Neutral)
            Dim export As FlatButton = AddButton("Export", ButtonStyle.Neutral, 104)
            Dim import As FlatButton = AddButton("Import", ButtonStyle.Neutral, 104)
            export.Glyph = Theme.IcoUp
            import.Glyph = Theme.IcoDown
            AddHandler export.Click, Sub(sender, e) ExportList()
            AddHandler import.Click, Sub(sender, e) ImportList()
            AddHandler ok.Click, Sub(sender, e) DialogResult = DialogResult.OK
            AddHandler cancel.Click, Sub(sender, e) DialogResult = DialogResult.Cancel
            RefreshList(_servers.Find(Function(x) Signaling.SameServer(x.Url, chosen)))
        End Sub

        Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
            _testCts?.Cancel()
            MyBase.OnFormClosed(e)
        End Sub

        Private Sub ExportList()
            Using d As New SaveFileDialog() With {.Title = "Export servers", .Filter = "MovieRoom servers (*.json)|*.json", .FileName = "MovieRoom servers.json",
                                                  .InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)}
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    IO.File.WriteAllText(d.FileName, AppSettings.ExportServers(_servers))
                    SetStatus("Exported " & _servers.Count & " server(s) to " & IO.Path.GetFileName(d.FileName) & ".", Theme.Green)
                Catch ex As Exception
                    SetStatus("Could not export: " & ex.Message, Theme.Red)
                End Try
            End Using
        End Sub

        Private Sub ImportList()
            Using d As New OpenFileDialog() With {.Title = "Import servers", .Filter = "MovieRoom servers (*.json)|*.json|All files|*.*",
                                                  .InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)}
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    Dim info As New IO.FileInfo(d.FileName)
                    If info.Length > 256 * 1024 Then Throw New IO.InvalidDataException("The file is too big to be a servers file.")
                    Dim imported As List(Of SignalServerEntry) = AppSettings.ParseServers(IO.File.ReadAllText(d.FileName))
                    If imported.Count = 0 Then
                        SetStatus("No servers found in that file.", Theme.Amber)
                        Return
                    End If
                    Dim added As Integer = AppSettings.MergeServers(_servers, imported)
                    RefreshList(_servers.Find(Function(x) Signaling.SameServer(x.Url, imported(0).Url)))
                    SetStatus("Imported: " & added & " new, " & (imported.Count - added) & " already in the list. Press Use this to choose one.", Theme.Green)
                Catch ex As Exception
                    SetStatus("Could not import: " & ex.Message, Theme.Red)
                End Try
            End Using
        End Sub

        Private Function Selected() As SignalServerEntry
            Dim s As SignalServerEntry = TryCast(_list.SelectedItem, SignalServerEntry)
            If s Is Nothing Then SetStatus("Select a server first.", Theme.Amber)
            Return s
        End Function

        Private Sub SetStatus(text As String, color As Color)
            _status.Text = text
            _status.ForeColor = color
        End Sub

        Private Sub RefreshList(selectItem As SignalServerEntry)
            _list.BeginUpdate()
            _list.Items.Clear()
            For Each s As SignalServerEntry In _servers
                _list.Items.Add(s)
            Next
            _list.EndUpdate()
            If selectItem IsNot Nothing Then
                _list.SelectedItem = selectItem
            ElseIf _list.Items.Count > 0 Then
                _list.SelectedIndex = 0
            End If
            _list.Invalidate()
        End Sub

        Private Sub UseSelected()
            Dim s As SignalServerEntry = Selected()
            If s Is Nothing Then Return
            _list.InUse = s.Url
            _list.Invalidate()
            SetStatus("Now using """ & s.Name & """.", Theme.Green)
        End Sub

        Private Sub EditSelected()
            Dim s As SignalServerEntry = Selected()
            If s Is Nothing Then Return
            Using d As New ServerEditDialog("Edit server", s.Name, s.Url)
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                Dim wasInUse As Boolean = Signaling.SameServer(s.Url, _list.InUse)
                Dim other As SignalServerEntry = _servers.Find(Function(x) x IsNot s AndAlso Signaling.SameServer(x.Url, d.Url))
                If other IsNot Nothing Then _servers.Remove(other)
                s.Name = d.ServerName
                s.Url = d.Url
                If wasInUse Then _list.InUse = s.Url
                RefreshList(s)
                SetStatus("Saved.", Theme.Muted)
            End Using
        End Sub
    End Class

    ''' <summary>Name and address of one server, with a Test button.</summary>
    Public Class ServerEditDialog
        Inherits DialogBase

        Private ReadOnly _nameBox As New TextBox() With {.MaxLength = 40}
        Private ReadOnly _urlBox As New TextBox() With {.MaxLength = 200}
        Private ReadOnly _status As Label
        Private _testCts As CancellationTokenSource

        Public Property ServerName As String = ""
        Public Property Url As String = ""

        ' (parameter names differ from the Url/ServerName properties: VB names are not case-sensitive, so a parameter
        '  called "url" would hide the Url property inside this constructor and its lambdas)
        Public Sub New(title As String, startName As String, startUrl As String)
            MyBase.New(title, 520, 330)
            Place(Theme.MakeLabel("Name", True), 0, 2)
            Theme.StyleInput(_nameBox) : _nameBox.Text = startName
            Place(_nameBox, 0, 24, ContentWidth)
            Place(Theme.MakeLabel("Address (an ntfy server)", True), 0, 68)
            Theme.StyleInput(_urlBox) : _urlBox.Text = startUrl
            Place(_urlBox, 0, 90, ContentWidth - 104)
            Dim test As New FlatButton() With {.Text = "Test", .Glyph = Theme.IcoLink, .Kind = ButtonStyle.Neutral, .Size = New Size(94, 30)}
            Place(test, ContentWidth - 94, 89)
            _status = Theme.MakeLabel("For example http://YOUR-SERVER-IP:8085 or https://ntfy.sh", True, Theme.SmallFont)
            _status.MaximumSize = New Size(ContentWidth, 0)
            Place(_status, 0, 132)

            AddHandler test.Click, Async Sub(sender, e)
                                       _testCts?.Cancel()
                                       _testCts = New CancellationTokenSource()
                                       Dim ct As CancellationToken = _testCts.Token
                                       _status.ForeColor = Theme.Muted
                                       _status.Text = "Testing..."
                                       Dim err As String = Await Signaling.TestServerAsync(_urlBox.Text, ct)
                                       If ct.IsCancellationRequested OrElse IsDisposed Then Return
                                       _status.ForeColor = If(err Is Nothing, Theme.Green, Theme.Red)
                                       _status.Text = If(err, "It works.")
                                   End Sub

            Dim ok As FlatButton = AddButton("Save", ButtonStyle.Primary)
            Dim cancel As FlatButton = AddButton("Cancel", ButtonStyle.Neutral)
            AddHandler cancel.Click, Sub(sender, e) DialogResult = DialogResult.Cancel
            AddHandler ok.Click, Sub(sender, e)
                                     Dim u As String = Signaling.NormalizeServer(_urlBox.Text)
                                     If u Is Nothing Then
                                         _status.ForeColor = Theme.Red
                                         _status.Text = "Type an address like http://1.2.3.4:8085 or https://ntfy.sh"
                                         _urlBox.Focus()
                                         Return
                                     End If
                                     Me.Url = u
                                     Me.ServerName = If(_nameBox.Text.Trim() <> "", _nameBox.Text.Trim(), New Uri(u).Host)
                                     DialogResult = DialogResult.OK
                                 End Sub
        End Sub

        Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
            _testCts?.Cancel()
            MyBase.OnFormClosed(e)
        End Sub
    End Class

End Namespace

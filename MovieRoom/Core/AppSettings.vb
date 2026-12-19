Option Strict On
Imports System.IO
Imports System.Text.Json
Imports System.Collections.Generic

Namespace MovieRoom

    ''' <summary>How this viewer sees subtitles (never sent to others).</summary>
    Public Class SubtitleStyle
        Public Property FontSize As Integer = 46
        Public Property TextColor As String = "#FFFFFF"
        Public Property OutlineColor As String = "#000000"
        Public Property OutlineSize As Double = 2.5
        Public Property Bold As Boolean = True
        Public Property Background As Boolean = False
        ''' <summary>0 = top, 100 = bottom of the picture.</summary>
        Public Property Position As Integer = 95
        ''' <summary>Seconds; positive shows them later.</summary>
        Public Property Delay As Double = 0
        ''' <summary>Use this style for styled (.ass) subtitles too.</summary>
        Public Property OverrideStyled As Boolean = False
        ''' <summary>Code page for subtitle files that are not UTF-8 (0 = this PC's default, e.g. Greek 1253).</summary>
        Public Property CodePage As Integer = 0
    End Class

    ''' <summary>One signalling (ntfy) server in the user's list.</summary>
    Public Class SignalServerEntry
        Public Property Name As String = ""
        Public Property Url As String = ""

        Public Function Copy() As SignalServerEntry
            Return New SignalServerEntry With {.Name = Name, .Url = Url}
        End Function
    End Class

    Public Class AppSettings
        Public Const DefaultServer As String = "https://ntfy.sh"
        Public Const DefaultServerName As String = "ntfy.sh (public)"

        Public Property Name As String = ""
        Public Property Volume As Integer = 80
        Public Property Port As Integer = 47800
        ''' <summary>The server in use (one of SignalServers).</summary>
        Public Property SignalServer As String = "https://ntfy.sh"
        Public Property SignalServers As New System.Collections.Generic.List(Of SignalServerEntry)
        Public Property PushToTalkKey As String = "V"
        Public Property MicDevice As Integer = 0
        Public Property ShowChatOnVideo As Boolean = True
        Public Property LastMode As Integer = 0
        Public Property LastHostOnly As Boolean = False
        Public Property LastAutoPause As Boolean = True
        Public Property LastShowLan As Boolean = True
        Public Property LastShowPublic As Boolean = False
        Public Property LastRoomName As String = ""
        Public Property CheckUpdates As Boolean = True
        Public Property RecentCodes As New System.Collections.Generic.List(Of String)
        Public Property Subtitles As New SubtitleStyle()
        Public Property WindowWidth As Integer = 0
        Public Property WindowHeight As Integer = 0
        Public Property SidePanelVisible As Boolean = True

        Private Shared _current As AppSettings

        Public Shared ReadOnly Property Current As AppSettings
            Get
                If _current Is Nothing Then _current = Load()
                Return _current
            End Get
        End Property

        Private Shared Function FilePath() As String
            Return Path.Combine(AppPaths.DataFolder(), "settings.json")
        End Function

        Public Shared Function Load() As AppSettings
            Try
                Dim f As String = FilePath()
                If File.Exists(f) Then
                    Dim s As AppSettings = JsonSerializer.Deserialize(Of AppSettings)(File.ReadAllText(f))
                    If s IsNot Nothing Then
                        If s.Subtitles Is Nothing Then s.Subtitles = New SubtitleStyle()
                        If s.RecentCodes Is Nothing Then s.RecentCodes = New System.Collections.Generic.List(Of String)
                        s.Volume = Math.Max(0, Math.Min(100, s.Volume))
                        If s.Port < 1024 OrElse s.Port > 65000 Then s.Port = 47800
                        s.EnsureServers()
                        Return s
                    End If
                End If
            Catch ex As Exception
                Log.Write("Settings could not be read, using defaults", ex)
            End Try
            Dim fresh As New AppSettings()
            fresh.EnsureServers()
            Return fresh
        End Function

        ''' <summary>The servers as a small JSON file to share or back up (no other settings).</summary>
        Public Shared Function ExportServers(servers As IEnumerable(Of SignalServerEntry)) As String
            Dim arr As New System.Text.Json.Nodes.JsonArray()
            For Each s As SignalServerEntry In servers
                Dim u As String = Signaling.NormalizeServer(s.Url)
                If u Is Nothing Then Continue For
                arr.Add(New System.Text.Json.Nodes.JsonObject From {{"name", s.Name}, {"url", u}})
            Next
            Dim root As New System.Text.Json.Nodes.JsonObject From {{"movieroom", "servers"}, {"version", 1}, {"servers", arr}}
            Return root.ToJsonString(New JsonSerializerOptions With {.WriteIndented = True})
        End Function

        ''' <summary>Reads servers from an exported file; bad entries are skipped. Throws if the file isn't a server list.</summary>
        Public Shared Function ParseServers(json As String) As List(Of SignalServerEntry)
            Dim root As System.Text.Json.Nodes.JsonObject = TryCast(System.Text.Json.Nodes.JsonNode.Parse(json), System.Text.Json.Nodes.JsonObject)
            Dim arr As System.Text.Json.Nodes.JsonArray = If(root Is Nothing, Nothing, TryCast(root("servers"), System.Text.Json.Nodes.JsonArray))
            If arr Is Nothing Then Throw New InvalidDataException("This is not a MovieRoom servers file.")
            Dim result As New List(Of SignalServerEntry)
            For Each n As System.Text.Json.Nodes.JsonNode In arr
                Dim o As System.Text.Json.Nodes.JsonObject = TryCast(n, System.Text.Json.Nodes.JsonObject)
                If o Is Nothing Then Continue For
                Dim u As String = Nothing, name As String = ""
                Try
                    u = Signaling.NormalizeServer(o("url")?.GetValue(Of String)())
                    name = If(o("name")?.GetValue(Of String)(), "").Trim()
                Catch
                End Try
                If u Is Nothing OrElse result.Exists(Function(x) Signaling.SameServer(x.Url, u)) Then Continue For
                If name = "" Then name = New Uri(u).Host
                If name.Length > 40 Then name = name.Substring(0, 40)
                result.Add(New SignalServerEntry With {.Name = name, .Url = u})
            Next
            Return result
        End Function

        ''' <summary>Adds imported servers to a list: new addresses are added, known ones get the imported name. Returns how many were new.</summary>
        Public Shared Function MergeServers(target As List(Of SignalServerEntry), imported As IEnumerable(Of SignalServerEntry)) As Integer
            Dim added As Integer = 0
            For Each s As SignalServerEntry In imported
                Dim known As SignalServerEntry = target.Find(Function(x) Signaling.SameServer(x.Url, s.Url))
                If known IsNot Nothing Then
                    known.Name = s.Name
                Else
                    target.Add(s.Copy())
                    added += 1
                End If
            Next
            Return added
        End Function

        ''' <summary>Keeps the server list usable: valid addresses, never empty, and the server in use is in it.</summary>
        Public Sub EnsureServers()
            If SignalServers Is Nothing Then SignalServers = New System.Collections.Generic.List(Of SignalServerEntry)
            SignalServers.RemoveAll(Function(x) x Is Nothing OrElse Signaling.NormalizeServer(x.Url) Is Nothing)
            For Each x As SignalServerEntry In SignalServers
                x.Url = Signaling.NormalizeServer(x.Url)
                If String.IsNullOrWhiteSpace(x.Name) Then x.Name = New Uri(x.Url).Host
            Next
            If SignalServers.Count = 0 Then SignalServers.Add(New SignalServerEntry With {.Name = DefaultServerName, .Url = DefaultServer})
            Dim cur As String = Signaling.NormalizeServer(SignalServer)
            If cur Is Nothing Then cur = SignalServers(0).Url
            Dim found As SignalServerEntry = SignalServers.Find(Function(x) Signaling.SameServer(x.Url, cur))
            If found Is Nothing Then
                found = New SignalServerEntry With {.Name = "My server", .Url = cur}
                SignalServers.Add(found)
            End If
            SignalServer = found.Url
        End Sub

        Public Sub Save()
            Try
                Dim tmp As String = FilePath() & ".tmp"
                File.WriteAllText(tmp, JsonSerializer.Serialize(Me, New JsonSerializerOptions With {.WriteIndented = True}))
                File.Move(tmp, FilePath(), overwrite:=True)
            Catch ex As Exception
                Log.Write("Settings could not be saved", ex)
            End Try
        End Sub
    End Class

End Namespace

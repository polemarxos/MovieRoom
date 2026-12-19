Option Strict On
Imports System.IO
Imports System.Text.Json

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

    Public Class AppSettings
        Public Property Name As String = ""
        Public Property Volume As Integer = 80
        Public Property Port As Integer = 47800
        Public Property SignalServer As String = "https://ntfy.sh"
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
                        If String.IsNullOrWhiteSpace(s.SignalServer) Then s.SignalServer = "https://ntfy.sh"
                        Return s
                    End If
                End If
            Catch ex As Exception
                Log.Write("Settings could not be read, using defaults", ex)
            End Try
            Return New AppSettings()
        End Function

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

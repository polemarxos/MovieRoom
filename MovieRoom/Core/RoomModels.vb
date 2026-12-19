Option Strict On
Imports System.Collections.Generic
Imports System.Linq
Imports System.Text.Json.Nodes

Namespace MovieRoom

    Public Module Json
        ' Values made in memory (o("x") = 5) and values read from text behave differently in System.Text.Json
        ' (GetValue(Of Long) fails on an in-memory Integer), so numbers and booleans are read through their JSON text.

        Private Function Node(o As JsonObject, name As String) As JsonNode
            Dim n As JsonNode = Nothing
            If o Is Nothing OrElse Not o.TryGetPropertyValue(name, n) Then Return Nothing
            Return n
        End Function

        Public Function Str(o As JsonObject, name As String, Optional def As String = "") As String
            Dim n As JsonNode = Node(o, name)
            If n Is Nothing Then Return def
            If n.GetValueKind() = System.Text.Json.JsonValueKind.String Then Return n.GetValue(Of String)()
            Return n.ToJsonString()
        End Function

        Public Function Num(o As JsonObject, name As String, Optional def As Double = 0) As Double
            Dim n As JsonNode = Node(o, name)
            If n Is Nothing Then Return def
            Dim text As String = If(n.GetValueKind() = System.Text.Json.JsonValueKind.String, n.GetValue(Of String)(), n.ToJsonString())
            Dim d As Double
            If Double.TryParse(text, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, d) Then Return d
            Return def
        End Function

        Public Function Int(o As JsonObject, name As String, Optional def As Long = 0) As Long
            Dim n As JsonNode = Node(o, name)
            If n Is Nothing Then Return def
            Dim text As String = If(n.GetValueKind() = System.Text.Json.JsonValueKind.String, n.GetValue(Of String)(), n.ToJsonString())
            Dim l As Long
            If Long.TryParse(text, Globalization.NumberStyles.Integer, Globalization.CultureInfo.InvariantCulture, l) Then Return l
            Dim d As Double
            If Double.TryParse(text, Globalization.NumberStyles.Float, Globalization.CultureInfo.InvariantCulture, d) AndAlso Not Double.IsNaN(d) AndAlso Math.Abs(d) < 9.0E+18 Then Return CLng(Math.Round(d))
            Return def
        End Function

        Public Function Bool(o As JsonObject, name As String, Optional def As Boolean = False) As Boolean
            Dim n As JsonNode = Node(o, name)
            If n Is Nothing Then Return def
            Select Case n.GetValueKind()
                Case System.Text.Json.JsonValueKind.True : Return True
                Case System.Text.Json.JsonValueKind.False : Return False
                Case Else : Return def
            End Select
        End Function

        Public Function Msg(type As String) As JsonObject
            Dim o As New JsonObject()
            o("t") = type
            Return o
        End Function
    End Module

    Public Enum RoomMode
        Stream = 0      ' the host's app sends the movie to everyone
        Sync = 1        ' everyone has the same file; only play/pause/seek are shared
    End Enum

    Public Class Member
        Public Id As Integer
        Public Name As String = ""
        Public IsHost As Boolean
        Public Ready As Boolean
        Public Buffering As Boolean
        Public HasFile As Boolean = True
        ''' <summary>Not sent: set by the receiving app while voice from this member is playing.</summary>
        Public SpeakingUntil As DateTime

        Public Function ToJson() As JsonObject
            Dim o As New JsonObject()
            o("id") = Id : o("n") = Name : o("h") = IsHost : o("r") = Ready : o("b") = Buffering : o("f") = HasFile
            Return o
        End Function

        Public Shared Function FromJson(o As JsonObject) As Member
            Return New Member With {.Id = CInt(Json.Int(o, "id")), .Name = Json.Str(o, "n"), .IsHost = Json.Bool(o, "h"),
                                    .Ready = Json.Bool(o, "r"), .Buffering = Json.Bool(o, "b"), .HasFile = Json.Bool(o, "f", True)}
        End Function
    End Class

    Public Class PlaylistItem
        Public Id As Integer
        Public Title As String = ""
        Public Size As Long
        Public Fingerprint As String = ""
        Public Duration As Double
        ''' <summary>Host only: the file on the host's PC (never sent).</summary>
        Public LocalPath As String = ""

        Public Function ToJson() As JsonObject
            Dim o As New JsonObject()
            o("id") = Id : o("n") = Title : o("s") = Size : o("fp") = Fingerprint : o("d") = Duration
            Return o
        End Function

        Public Shared Function FromJson(o As JsonObject) As PlaylistItem
            Return New PlaylistItem With {.Id = CInt(Json.Int(o, "id")), .Title = Json.Str(o, "n"), .Size = Json.Int(o, "s"),
                                          .Fingerprint = Json.Str(o, "fp"), .Duration = Json.Num(o, "d")}
        End Function

        ''' <summary>File extension of the title (".mkv"), used in stream URLs so the player recognises the format.</summary>
        Public Function Extension() As String
            Dim e As String = System.IO.Path.GetExtension(Title)
            If String.IsNullOrEmpty(e) OrElse e.Length > 6 Then Return ".bin"
            Return e.ToLowerInvariant()
        End Function
    End Class

    Public Class Playback
        Public Playing As Boolean
        Public Position As Double              ' seconds, valid at HostMs
        Public HostMs As Long                  ' host clock (ms) when Position was set
        Public ItemId As Integer = -1
        Public Reason As String = ""           ' why it is paused: "" / "buffering" / "ready"

        Public Function ToJson() As JsonObject
            Dim o As JsonObject = Json.Msg("pb")
            o("p") = Playing : o("x") = Position : o("h") = HostMs : o("i") = ItemId : o("r") = Reason
            Return o
        End Function

        Public Shared Function FromJson(o As JsonObject) As Playback
            Return New Playback With {.Playing = Json.Bool(o, "p"), .Position = Json.Num(o, "x"), .HostMs = Json.Int(o, "h"),
                                      .ItemId = CInt(Json.Int(o, "i", -1)), .Reason = Json.Str(o, "r")}
        End Function

        Public Function Clone() As Playback
            Return DirectCast(MemberwiseClone(), Playback)
        End Function

        ''' <summary>Where the movie should be at host time nowMs.</summary>
        Public Function PositionAt(nowMs As Long) As Double
            If Not Playing Then Return Position
            Return Position + Math.Max(0, nowMs - HostMs) / 1000.0
        End Function
    End Class

    Public Class SubtitleState
        Public Kind As String = "none"         ' none / file / track
        Public Name As String = ""
        Public Content As String = ""          ' the subtitle file (UTF-8 text) when Kind = file
        Public Format As String = "srt"        ' file extension without the dot
        Public TrackId As Integer
        Public Version As Integer

        Public Function ToJson() As JsonObject
            Dim o As JsonObject = Json.Msg("subs")
            o("k") = Kind : o("n") = Name : o("c") = Content : o("fm") = Format : o("tr") = TrackId : o("v") = Version
            Return o
        End Function

        Public Shared Function FromJson(o As JsonObject) As SubtitleState
            Return New SubtitleState With {.Kind = Json.Str(o, "k", "none"), .Name = Json.Str(o, "n"), .Content = Json.Str(o, "c"),
                                           .Format = Json.Str(o, "fm", "srt"), .TrackId = CInt(Json.Int(o, "tr")), .Version = CInt(Json.Int(o, "v"))}
        End Function
    End Class

    ''' <summary>Everything about the room except the playback clock and the subtitles (sent as "room").</summary>
    Public Class RoomState
        Public Mode As RoomMode
        Public HostOnly As Boolean
        Public AutoPause As Boolean = True
        Public ReadyCheck As Boolean
        Public Members As New List(Of Member)
        Public Playlist As New List(Of PlaylistItem)

        Public Function ToJson() As JsonObject
            Dim o As JsonObject = Json.Msg("room")
            o("m") = If(Mode = RoomMode.Sync, "sync", "stream")
            o("ho") = HostOnly : o("ap") = AutoPause : o("rc") = ReadyCheck
            Dim ms As New JsonArray()
            For Each m As Member In Members
                ms.Add(m.ToJson())
            Next
            o("mem") = ms
            Dim pl As New JsonArray()
            For Each p As PlaylistItem In Playlist
                pl.Add(p.ToJson())
            Next
            o("pl") = pl
            Return o
        End Function

        Public Shared Function FromJson(o As JsonObject) As RoomState
            Dim r As New RoomState With {
                .Mode = If(Json.Str(o, "m") = "sync", RoomMode.Sync, RoomMode.Stream),
                .HostOnly = Json.Bool(o, "ho"), .AutoPause = Json.Bool(o, "ap", True), .ReadyCheck = Json.Bool(o, "rc")}
            Dim ms As JsonArray = TryCast(o("mem"), JsonArray)
            If ms IsNot Nothing Then
                For Each n As JsonNode In ms
                    If TypeOf n Is JsonObject Then r.Members.Add(Member.FromJson(DirectCast(n, JsonObject)))
                Next
            End If
            Dim pl As JsonArray = TryCast(o("pl"), JsonArray)
            If pl IsNot Nothing Then
                For Each n As JsonNode In pl
                    If TypeOf n Is JsonObject Then r.Playlist.Add(PlaylistItem.FromJson(DirectCast(n, JsonObject)))
                Next
            End If
            Return r
        End Function

        Public Function FindItem(id As Integer) As PlaylistItem
            Return Playlist.FirstOrDefault(Function(p) p.Id = id)
        End Function

        Public Function FindMember(id As Integer) As Member
            Return Members.FirstOrDefault(Function(m) m.Id = id)
        End Function
    End Class

    ''' <summary>How a player that drifted away from the room's clock is brought back.</summary>
    Public Structure SyncDecision
        Public Seek As Boolean
        Public SeekTo As Double
        Public Speed As Double
    End Structure

    Public Module SyncMath
        Public Const SeekThreshold As Double = 1.5       ' further off than this: jump
        Public Const NudgeThreshold As Double = 0.12     ' between this and the jump: play slightly faster/slower
        Public Const MaxNudge As Double = 0.06           ' at most ±6 % speed (not audible)

        ''' <summary>expected/actual in seconds. Positive drift = this player is behind.</summary>
        Public Function Decide(expected As Double, actual As Double, playing As Boolean) As SyncDecision
            Dim d As SyncDecision
            d.Speed = 1.0
            Dim drift As Double = expected - actual
            If Not playing Then
                If Math.Abs(drift) > 0.25 Then
                    d.Seek = True
                    d.SeekTo = Math.Max(0, expected)
                End If
                Return d
            End If
            If Math.Abs(drift) > SeekThreshold Then
                d.Seek = True
                d.SeekTo = Math.Max(0, expected + 0.15)       ' a little ahead: the seek itself takes a moment
            ElseIf Math.Abs(drift) > NudgeThreshold Then
                d.Speed = 1.0 + Math.Max(-MaxNudge, Math.Min(MaxNudge, drift * 0.1))
            End If
            Return d
        End Function

        ''' <summary>"1:02:14" or "4:05".</summary>
        Public Function FormatTime(seconds As Double) As String
            If Double.IsNaN(seconds) OrElse seconds < 0 Then seconds = 0
            Dim t As TimeSpan = TimeSpan.FromSeconds(Math.Floor(seconds))
            If t.TotalHours >= 1 Then Return CInt(Math.Floor(t.TotalHours)).ToString() & ":" & t.Minutes.ToString("00") & ":" & t.Seconds.ToString("00")
            Return t.Minutes.ToString() & ":" & t.Seconds.ToString("00")
        End Function
    End Module

    ''' <summary>Clock offset to the host from ping/pong pairs (the answers with the shortest round trip are the most exact).</summary>
    Public Class ClockSync
        Private ReadOnly _samples As New List(Of (Rtt As Long, Offset As Long))
        Private ReadOnly _gate As New Object()

        Public Sub AddSample(sentLocalMs As Long, hostMs As Long, receivedLocalMs As Long)
            Dim rtt As Long = receivedLocalMs - sentLocalMs
            If rtt < 0 OrElse rtt > 10000 Then Return
            Dim offset As Long = hostMs - (sentLocalMs + rtt \ 2)
            SyncLock _gate
                _samples.Add((rtt, offset))
                If _samples.Count > 12 Then _samples.RemoveAt(0)
            End SyncLock
        End Sub

        Public ReadOnly Property HasSamples As Boolean
            Get
                SyncLock _gate
                    Return _samples.Count > 0
                End SyncLock
            End Get
        End Property

        Public ReadOnly Property OffsetMs As Long
            Get
                SyncLock _gate
                    If _samples.Count = 0 Then Return 0
                    Return _samples.OrderBy(Function(s) s.Rtt).First().Offset
                End SyncLock
            End Get
        End Property

        Public ReadOnly Property RttMs As Long
            Get
                SyncLock _gate
                    If _samples.Count = 0 Then Return 0
                    Return _samples.Min(Function(s) s.Rtt)
                End SyncLock
            End Get
        End Property
    End Class

End Namespace

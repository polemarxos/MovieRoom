Option Strict On
Imports System.Collections.Generic
Imports System.Linq
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks

Namespace MovieRoom

    ''' <summary>
    ''' What the window sees of a room, the same for the host and for guests. The host's app keeps the room's clock;
    ''' every player (the host's too) follows it. Events come from background threads.
    ''' </summary>
    Public MustInherit Class Room
        Implements IDisposable

        Protected ReadOnly Gate As New Object()
        Protected _state As New RoomState()
        Protected _pb As New Playback()
        Protected _subs As New SubtitleState()

        Public Event RoomChanged()
        Public Event PlaybackChanged()
        Public Event SubtitlesChanged()
        Public Event ChatReceived(name As String, text As String, isMe As Boolean)
        Public Event ReactionReceived(name As String, emoji As String)
        Public Event ActivityReceived(text As String)
        Public Event VoiceReceived(memberId As Integer, data As Byte())
        Public Event Disconnected(reason As String)
        Public Event StatusChanged(text As String)

        Public Property MyId As Integer
        Public Property MyName As String = ""
        Public Property Code As String = ""
        Public ReadOnly Property IsHost As Boolean
            Get
                Return TypeOf Me Is HostRoom
            End Get
        End Property

        ''' <summary>Monotonic local milliseconds.</summary>
        Public Shared Function LocalMs() As Long
            Return Environment.TickCount64
        End Function

        ''' <summary>The room clock (the host's local clock).</summary>
        Public MustOverride Function HostNowMs() As Long

        ''' <summary>False until a guest knows how far its clock is from the host's (players wait for it).</summary>
        Public Overridable ReadOnly Property ClockReady As Boolean
            Get
                Return True
            End Get
        End Property

        ''' <summary>Copies, safe to use on the UI thread.</summary>
        Public Function State() As RoomState
            SyncLock Gate
                Return RoomState.FromJson(_state.ToJson())
            End SyncLock
        End Function

        Public Function CurrentPlayback() As Playback
            SyncLock Gate
                Return _pb.Clone()
            End SyncLock
        End Function

        Public Function Subtitles() As SubtitleState
            SyncLock Gate
                Return SubtitleState.FromJson(_subs.ToJson())
            End SyncLock
        End Function

        Public Function ExpectedPosition() As Double
            SyncLock Gate
                Return _pb.PositionAt(HostNowMs())
            End SyncLock
        End Function

        Public Function CurrentItem() As PlaylistItem
            SyncLock Gate
                Dim it As PlaylistItem = _state.FindItem(_pb.ItemId)
                If it Is Nothing Then Return Nothing
                Dim copy As PlaylistItem = PlaylistItem.FromJson(it.ToJson())
                copy.LocalPath = it.LocalPath
                Return copy
            End SyncLock
        End Function

        Public Function MemberName(id As Integer) As String
            SyncLock Gate
                Dim m As Member = _state.FindMember(id)
                Return If(m Is Nothing, "Someone", m.Name)
            End SyncLock
        End Function

        ' ---------- actions every member can take (the host checks them) ----------

        ''' <summary>action: play / pause / toggle / seek (pos in seconds).</summary>
        Public MustOverride Sub Command(action As String, Optional pos As Double = 0)
        Public MustOverride Sub SendChat(text As String)
        Public MustOverride Sub SendReaction(emoji As String)
        Public MustOverride Sub SetReady(ready As Boolean)
        Public MustOverride Sub ReportBuffering(buffering As Boolean)
        Public MustOverride Sub SendVoice(data As Byte())
        ''' <summary>Sync mode: whether this member has picked a matching copy of the current file.</summary>
        Public MustOverride Sub ReportHasFile(hasFile As Boolean)

        ' ---------- raising events ----------

        Protected Sub OnRoomChanged()
            RaiseEvent RoomChanged()
        End Sub
        Protected Sub OnPlaybackChanged()
            RaiseEvent PlaybackChanged()
        End Sub
        Protected Sub OnSubtitlesChanged()
            RaiseEvent SubtitlesChanged()
        End Sub
        Protected Sub OnChat(name As String, text As String, isMe As Boolean)
            RaiseEvent ChatReceived(name, text, isMe)
        End Sub
        Protected Sub OnReaction(name As String, emoji As String)
            RaiseEvent ReactionReceived(name, emoji)
        End Sub
        Protected Sub OnActivity(text As String)
            RaiseEvent ActivityReceived(text)
        End Sub
        Protected Sub OnVoice(memberId As Integer, data As Byte())
            RaiseEvent VoiceReceived(memberId, data)
        End Sub
        Protected Sub OnDisconnected(reason As String)
            RaiseEvent Disconnected(reason)
        End Sub
        Protected Sub OnStatus(text As String)
            RaiseEvent StatusChanged(text)
        End Sub

        ''' <summary>Chat text: trimmed, single line breaks kept, at most 500 characters.</summary>
        Public Shared Function CleanChat(text As String) As String
            If text Is Nothing Then Return ""
            Dim t As String = text.Replace(vbCr, "").Trim()
            If t.Length > 500 Then t = t.Substring(0, 500)
            Return t
        End Function

        Public Shared ReadOnly Reactions As String() = {ChrW(&H2764), "😂", "😮", "👏", "🔥", "👍"}

        Public Shared Function CleanName(name As String) As String
            Dim t As String = If(name, "").Replace(vbCr, " ").Replace(vbLf, " ").Trim()
            If t.Length > 24 Then t = t.Substring(0, 24).Trim()
            If t = "" Then t = "Guest"
            Return t
        End Function

        Public MustOverride Sub Close()

        Public Sub Dispose() Implements IDisposable.Dispose
            Close()
        End Sub
    End Class

End Namespace

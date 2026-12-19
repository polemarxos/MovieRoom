Option Strict On
Imports System.Collections.Generic
Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.IO
Imports System.Linq
Imports System.Runtime.InteropServices
Imports System.Threading.Tasks
Imports System.Windows.Forms

Namespace MovieRoom

    ''' <summary>The room: video with controls, and People / Chat / Playlist on the right.</summary>
    Public Class RoomForm
        Inherits Form

        Private ReadOnly _room As Room
        Private ReadOnly _host As HostRoom
        Private ReadOnly _guest As GuestRoom
        Private _player As MpvPlayer
        Private _voice As VoiceChat
        Private ReadOnly _overlay As New OverlayForm()
        Private ReadOnly _settings As AppSettings = AppSettings.Current

        ' layout
        Private ReadOnly _top As New Panel() With {.Dock = DockStyle.Top, .Height = 52, .BackColor = Theme.Surface}
        Private ReadOnly _side As New Panel() With {.Dock = DockStyle.Right, .Width = 340, .BackColor = Theme.Surface}
        Private ReadOnly _sideSplit As New Panel() With {.Dock = DockStyle.Right, .Width = 1, .BackColor = Theme.Border}
        Private ReadOnly _main As New Panel() With {.Dock = DockStyle.Fill, .BackColor = Theme.VideoBg}
        Private ReadOnly _video As New Panel() With {.Dock = DockStyle.Fill, .BackColor = Theme.VideoBg}
        Private ReadOnly _bar As New Panel() With {.Dock = DockStyle.Bottom, .Height = 76, .BackColor = Theme.Surface}

        ' top bar
        Private ReadOnly _titleLabel As Label = Theme.MakeLabel("MovieRoom", False, Theme.UiBold)
        Private ReadOnly _modeLabel As Label = Theme.MakeLabel("", True, Theme.SmallFont)
        Private ReadOnly _codeButton As New FlatButton() With {.Kind = ButtonStyle.Neutral, .Glyph = Theme.IcoCopy, .Size = New Size(168, 34), .Font = New Font("Consolas", 11.0F, FontStyle.Bold)}
        Private ReadOnly _inviteButton As New FlatButton() With {.Kind = ButtonStyle.Primary, .Glyph = Theme.IcoLink, .Text = "Invite", .Size = New Size(100, 34)}
        Private ReadOnly _netLabel As Label = Theme.MakeLabel("", True, Theme.SmallFont)
        Private ReadOnly _panelButton As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = Theme.IcoPanel, .Size = New Size(38, 34)}
        Private ReadOnly _leaveButton As New FlatButton() With {.Kind = ButtonStyle.Danger, .Text = "Leave", .Size = New Size(84, 34)}

        ' controls bar
        Private ReadOnly _seek As New SeekBar()
        Private ReadOnly _playButton As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = Theme.IcoPlay, .BigGlyph = True, .Size = New Size(44, 40)}
        Private ReadOnly _timeLabel As Label = Theme.MakeLabel("0:00 / 0:00", False, Theme.UiFont)
        Private ReadOnly _muteButton As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = Theme.IcoVolume, .Size = New Size(38, 36)}
        Private ReadOnly _volume As New Slider() With {.Size = New Size(96, 22)}
        Private ReadOnly _readyButton As New FlatButton() With {.Kind = ButtonStyle.Primary, .Glyph = Theme.IcoCheck, .Text = "I'm ready", .Size = New Size(120, 36), .Visible = False}
        Private ReadOnly _ccButton As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = Theme.IcoCC, .Size = New Size(40, 36)}
        Private ReadOnly _micButton As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = Theme.IcoMic, .Size = New Size(40, 36), .ActiveColor = Theme.Green}
        Private ReadOnly _fullButton As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Glyph = Theme.IcoFullScreen, .Size = New Size(40, 36)}
        Private ReadOnly _tips As New ToolTip()

        ' side panel
        Private ReadOnly _tabs As New TabStrip() With {.Dock = DockStyle.Top}
        Private ReadOnly _peoplePage As New Panel() With {.Dock = DockStyle.Fill, .BackColor = Theme.Surface}
        Private ReadOnly _chatPage As New Panel() With {.Dock = DockStyle.Fill, .BackColor = Theme.Surface, .Visible = False}
        Private ReadOnly _listPage As New Panel() With {.Dock = DockStyle.Fill, .BackColor = Theme.Surface, .Visible = False}
        Private ReadOnly _members As New MemberList() With {.Dock = DockStyle.Fill}
        Private ReadOnly _chatLog As New RichTextBox() With {.Dock = DockStyle.Fill, .ReadOnly = True, .BorderStyle = BorderStyle.None, .BackColor = Theme.Surface,
                                                             .ForeColor = Theme.Text, .Font = Theme.UiFont, .DetectUrls = False, .ScrollBars = RichTextBoxScrollBars.Vertical}
        Private ReadOnly _chatInput As New TextBox() With {.MaxLength = 500}
        Private ReadOnly _playlist As New PlaylistBox() With {.Dock = DockStyle.Fill}
        Private ReadOnly _readyCheckButton As New FlatButton() With {.Kind = ButtonStyle.Neutral, .Glyph = Theme.IcoCheck, .Text = "Ready check", .Size = New Size(150, 34)}
        Private ReadOnly _hostOnlyCheck As New DarkCheck() With {.Text = "Only I control playback"}
        Private ReadOnly _autoPauseCheck As New DarkCheck() With {.Text = "Pause while someone loads"}
        Private ReadOnly _pickFileButton As New FlatButton() With {.Kind = ButtonStyle.Primary, .Glyph = Theme.IcoFolder, .Text = "Choose my copy", .Size = New Size(170, 34), .Visible = False}

        ' state
        Private ReadOnly _tick As New Timer() With {.Interval = 200}
        Private ReadOnly _pttTimer As New Timer() With {.Interval = 30}
        Private _loadedItemId As Integer = -1
        Private _loadedSource As String = ""
        Private _fileReady As Boolean
        Private _appliedSubsVersion As Integer = -1
        Private _lastSeekMs As Long
        Private _bufferingReported As Boolean
        Private _bufferingSinceMs As Long = -1
        Private _notBufferingSinceMs As Long = -1
        Private _endedItemId As Integer = -1
        Private _fullscreen As Boolean
        Private _prevBounds As Rectangle
        Private _prevState As FormWindowState
        Private _leaving As Boolean
        Private _pttHeld As Boolean
        Private _micHeld As Boolean
        Private _muted As Boolean
        Private ReadOnly _syncFiles As New Dictionary(Of Integer, String)       ' sync mode: item id -> my copy
        Private ReadOnly _askedForFile As New HashSet(Of Integer)
        Private _lastFolder As String = ""
        Private _ticks As Integer
        Private _hasFileReported As Integer = -1                              ' -1 unknown, 0 no, 1 yes (sent to the host)
        Private ReadOnly _autoMatchTried As New HashSet(Of Integer)
        Private ReadOnly _clickTimer As New Timer() With {.Interval = 280}     ' a single click waits: it may become a double click

        ''' <summary>For the GUI check (screenshots without mpv or a network).</summary>
        Public Property DemoMode As Boolean

        Public Sub New(room As Room)
            _room = room
            _host = TryCast(room, HostRoom)
            _guest = TryCast(room, GuestRoom)
            Theme.ApplyForm(Me)
            Text = "MovieRoom"
            AutoScaleMode = AutoScaleMode.Dpi
            AutoScaleDimensions = New SizeF(96.0F, 96.0F)
            StartPosition = FormStartPosition.CenterScreen
            MinimumSize = New Size(960, 600)
            Size = New Size(If(_settings.WindowWidth >= 960, _settings.WindowWidth, 1320), If(_settings.WindowHeight >= 600, _settings.WindowHeight, 800))
            KeyPreview = True
            AllowDrop = (_host IsNot Nothing)
            BuildLayout()
            HookRoom()
        End Sub

        ' ================================================================ layout

        Private Sub BuildLayout()
            SuspendLayout()
            ' --- top bar
            Dim icon As New PictureBox() With {.Image = Theme.AppImage(32), .SizeMode = PictureBoxSizeMode.Zoom, .Bounds = New Rectangle(14, 11, 30, 30), .BackColor = Color.Transparent}
            _titleLabel.Location = New Point(52, 8)
            _titleLabel.AutoSize = False
            _titleLabel.AutoEllipsis = True
            _titleLabel.Size = New Size(380, 22)
            _modeLabel.Location = New Point(53, 29)
            _modeLabel.AutoSize = False
            _modeLabel.AutoEllipsis = True
            _modeLabel.Size = New Size(380, 18)
            _top.Controls.AddRange({icon, _titleLabel, _modeLabel})
            Dim right As New FlowLayoutPanel() With {.Dock = DockStyle.Right, .FlowDirection = FlowDirection.RightToLeft, .AutoSize = True,
                                                      .WrapContents = False, .Padding = New Padding(0, 9, 10, 0), .BackColor = Color.Transparent}
            For Each c As Control In {_leaveButton, _panelButton, CType(_inviteButton, Control), _codeButton}
                c.Margin = New Padding(6, 0, 0, 0)
                right.Controls.Add(c)
            Next
            _netLabel.Margin = New Padding(6, 9, 8, 0)
            right.Controls.Add(_netLabel)
            _top.Controls.Add(right)
            AddHandler _top.Resize, Sub(s, e)
                                        Dim w As Integer = right.Left - _titleLabel.Left - 12
                                        _titleLabel.Width = Math.Max(60, w)
                                        _modeLabel.Width = Math.Max(60, w)
                                    End Sub
            _codeButton.Text = _room.Code
            _tips.SetToolTip(_codeButton, "Copy the room code")
            _tips.SetToolTip(_inviteButton, "Copy an invite message for your friends")
            _tips.SetToolTip(_panelButton, "Show or hide the side panel")
            Dim topLine As New Panel() With {.Dock = DockStyle.Bottom, .Height = 1, .BackColor = Theme.Border}
            _top.Controls.Add(topLine)

            ' --- controls bar
            _seek.Bounds = New Rectangle(8, 4, 600, 22)
            _seek.Anchor = AnchorStyles.Left Or AnchorStyles.Right Or AnchorStyles.Top
            _bar.Controls.Add(_seek)
            _playButton.Location = New Point(12, 30)
            _timeLabel.Location = New Point(64, 40)
            _bar.Controls.AddRange({_playButton, _timeLabel})
            Dim barRight As New FlowLayoutPanel() With {.Anchor = AnchorStyles.Right Or AnchorStyles.Top, .FlowDirection = FlowDirection.RightToLeft, .WrapContents = False,
                                                        .AutoSize = True, .BackColor = Color.Transparent, .Location = New Point(300, 32)}
            For Each c As Control In {CType(_fullButton, Control), _micButton, _ccButton, _volume, _muteButton, _readyButton}
                c.Margin = New Padding(4, If(c Is _volume, 8, 0), 0, 0)
                barRight.Controls.Add(c)
            Next
            _bar.Controls.Add(barRight)
            AddHandler _bar.Resize, Sub(s, e)
                                        _seek.Width = _bar.ClientSize.Width - 16
                                        barRight.Left = _bar.ClientSize.Width - barRight.Width - 10
                                    End Sub
            _tips.SetToolTip(_playButton, "Play / pause (Space)")
            _tips.SetToolTip(_ccButton, "Subtitles")
            _tips.SetToolTip(_micButton, "Hold to talk (or hold " & PttLabel() & ")")
            _tips.SetToolTip(_fullButton, "Full screen (F)")
            _tips.SetToolTip(_muteButton, "Mute (M)")
            _volume.Value = _settings.Volume

            _main.Controls.Add(_video)
            _main.Controls.Add(_bar)

            ' --- side panel
            _tabs.AddTab(Theme.IcoPeople, "People")
            _tabs.AddTab(Theme.IcoChat, "Chat")
            _tabs.AddTab(Theme.IcoList, "Playlist")
            BuildPeoplePage()
            BuildChatPage()
            BuildPlaylistPage()
            _side.Controls.AddRange({_peoplePage, _chatPage, _listPage})
            _side.Controls.Add(_tabs)
            _side.Visible = _settings.SidePanelVisible
            _sideSplit.Visible = _side.Visible

            Controls.Add(_main)
            Controls.Add(_sideSplit)
            Controls.Add(_side)
            Controls.Add(_top)
            ResumeLayout(True)

            AddHandler _tabs.SelectedChanged, Sub(s, e) ShowTab(_tabs.SelectedIndex)
            AddHandler _panelButton.Click, Sub(s, e) ToggleSidePanel()
            AddHandler _leaveButton.Click, Sub(s, e) LeaveRoom()
            AddHandler _codeButton.Click, Sub(s, e) CopyText(_room.Code, "Room code copied")
            AddHandler _inviteButton.Click, Sub(s, e) CopyInvite()
            AddHandler _playButton.Click, Sub(s, e) _room.Command("toggle")
            AddHandler _seek.SeekRequested, Sub(sec) _room.Command("seek", sec)
            AddHandler _volume.ValueChanged, Sub(s, e) VolumeChanged()
            AddHandler _muteButton.Click, Sub(s, e) ToggleMute()
            AddHandler _fullButton.Click, Sub(s, e) ToggleFullscreen()
            AddHandler _ccButton.Click, Sub(s, e) ShowSubtitleMenu()
            AddHandler _readyButton.Click, Sub(s, e) ToggleReady()
            AddHandler _micButton.Pressed, Sub(s, e)
                                               _micHeld = True
                                               UpdateTalking()
                                           End Sub
            AddHandler _micButton.Released, Sub(s, e)
                                                _micHeld = False
                                                UpdateTalking()
                                            End Sub
            AddHandler _tick.Tick, Sub(s, e) OnTick()
            AddHandler _clickTimer.Tick, Sub(s, e)
                                             _clickTimer.Stop()
                                             If _playButton.Enabled Then _room.Command("toggle")
                                         End Sub
            AddHandler _pttTimer.Tick, Sub(s, e) PollPushToTalk()
        End Sub

        Private Sub BuildPeoplePage()
            _members.MyId = _room.MyId
            Dim hostTools As New Panel() With {.Dock = DockStyle.Bottom, .Height = If(_host IsNot Nothing, 132, 0), .BackColor = Theme.Surface, .Padding = New Padding(14, 10, 14, 10)}
            If _host IsNot Nothing Then
                Theme.StyleCheck(_hostOnlyCheck)
                Theme.StyleCheck(_autoPauseCheck)
                _hostOnlyCheck.Checked = _host.Options.HostOnly
                _autoPauseCheck.Checked = _host.Options.AutoPause
                _readyCheckButton.Location = New Point(14, 12)
                _hostOnlyCheck.Location = New Point(14, 60)
                _autoPauseCheck.Location = New Point(14, 90)
                hostTools.Controls.AddRange({_readyCheckButton, _hostOnlyCheck, _autoPauseCheck})
                AddHandler _readyCheckButton.Click, Sub(s, e)
                                                        If _room.State().ReadyCheck Then _host.CancelReadyCheck() Else _host.StartReadyCheck()
                                                    End Sub
                AddHandler _hostOnlyCheck.CheckedChanged, Sub(s, e) _host.SetHostOnly(_hostOnlyCheck.Checked)
                AddHandler _autoPauseCheck.CheckedChanged, Sub(s, e) _host.SetAutoPause(_autoPauseCheck.Checked)
                _tips.SetToolTip(_readyCheckButton, "Pause and wait until everyone presses Ready, then start together")
                Dim menu As New ContextMenuStrip() With {.Renderer = New DarkMenuRenderer()}
                Dim kick As New ToolStripMenuItem("Remove from the room")
                AddHandler kick.Click, Sub(s, e)
                                           Dim m As Member = TryCast(_members.SelectedItem, Member)
                                           If m IsNot Nothing AndAlso Not m.IsHost AndAlso
                                              MessageBox.Show(Me, "Remove " & m.Name & " from the room?", "MovieRoom", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then
                                               _host.Kick(m.Id)
                                           End If
                                       End Sub
                menu.Items.Add(kick)
                AddHandler menu.Opening, Sub(s, e)
                                             Dim m As Member = TryCast(_members.SelectedItem, Member)
                                             If m Is Nothing OrElse m.IsHost Then e.Cancel = True
                                         End Sub
                _members.ContextMenuStrip = menu
                AddHandler _members.MouseDown, Sub(s, e)
                                                   Dim i As Integer = _members.IndexFromPoint(e.Location)
                                                   If i >= 0 Then _members.SelectedIndex = i
                                               End Sub
            End If
            Dim hostLine As New Panel() With {.Dock = DockStyle.Bottom, .Height = If(_host IsNot Nothing, 1, 0), .BackColor = Theme.Border}
            _peoplePage.Controls.Add(_members)
            _peoplePage.Controls.Add(hostLine)
            _peoplePage.Controls.Add(hostTools)
        End Sub

        Private Sub BuildChatPage()
            Dim reactions As New FlowLayoutPanel() With {.Dock = DockStyle.Bottom, .Height = 44, .Padding = New Padding(8, 4, 8, 0), .BackColor = Theme.Surface, .WrapContents = False}
            For Each emo As String In Room.Reactions
                Dim b As New FlatButton() With {.Kind = ButtonStyle.Ghost, .Text = emo, .Font = New Font("Segoe UI Emoji", 13.0F), .Size = New Size(46, 36), .Margin = New Padding(0, 0, 4, 0)}
                Dim e1 As String = emo
                AddHandler b.Click, Sub(s, e) _room.SendReaction(e1)
                _tips.SetToolTip(b, "Send a reaction everyone sees on the video")
                reactions.Controls.Add(b)
            Next
            Dim inputRow As New Panel() With {.Dock = DockStyle.Bottom, .Height = 50, .Padding = New Padding(10, 8, 10, 10), .BackColor = Theme.Surface}
            Theme.StyleInput(_chatInput)
            _chatInput.Dock = DockStyle.Fill
            Dim send As New FlatButton() With {.Kind = ButtonStyle.Primary, .Glyph = Theme.IcoSend, .Dock = DockStyle.Right, .Width = 42}
            Dim spacer As New Panel() With {.Dock = DockStyle.Right, .Width = 6, .BackColor = Theme.Surface}
            inputRow.Controls.Add(_chatInput)
            inputRow.Controls.Add(spacer)
            inputRow.Controls.Add(send)
            Dim logHolder As New Panel() With {.Dock = DockStyle.Fill, .Padding = New Padding(12, 8, 6, 4), .BackColor = Theme.Surface}
            logHolder.Controls.Add(_chatLog)
            _chatPage.Controls.Add(logHolder)
            _chatPage.Controls.Add(reactions)
            _chatPage.Controls.Add(inputRow)
            AddHandler send.Click, Sub(s, e) SendChat()
            AddHandler _chatInput.KeyDown, Sub(s, e)
                                               If e.KeyCode = Keys.Enter Then
                                                   e.SuppressKeyPress = True
                                                   SendChat()
                                               ElseIf e.KeyCode = Keys.Escape Then
                                                   e.SuppressKeyPress = True
                                                   _video.Focus()
                                               End If
                                           End Sub
            SetPlaceholder(_chatInput, "Say something...")
        End Sub

        Private Sub BuildPlaylistPage()
            Dim tools As New FlowLayoutPanel() With {.Dock = DockStyle.Bottom, .Height = 56, .Padding = New Padding(10, 10, 10, 8), .BackColor = Theme.Surface, .WrapContents = False}
            If _host IsNot Nothing Then
                Dim add As New FlatButton() With {.Kind = ButtonStyle.Primary, .Glyph = Theme.IcoAdd, .Text = "Add movies", .Size = New Size(128, 34), .Margin = New Padding(0, 0, 6, 0)}
                Dim playSel As New FlatButton() With {.Kind = ButtonStyle.Neutral, .Glyph = Theme.IcoPlay, .Size = New Size(38, 34), .Margin = New Padding(0, 0, 6, 0)}
                Dim up As New FlatButton() With {.Kind = ButtonStyle.Neutral, .Glyph = Theme.IcoUp, .Size = New Size(38, 34), .Margin = New Padding(0, 0, 6, 0)}
                Dim down As New FlatButton() With {.Kind = ButtonStyle.Neutral, .Glyph = Theme.IcoDown, .Size = New Size(38, 34), .Margin = New Padding(0, 0, 6, 0)}
                Dim del As New FlatButton() With {.Kind = ButtonStyle.Neutral, .Glyph = Theme.IcoDelete, .Size = New Size(38, 34), .Margin = New Padding(0)}
                tools.Controls.AddRange({add, playSel, up, down, del})
                _tips.SetToolTip(playSel, "Play the selected movie for everyone")
                _tips.SetToolTip(up, "Move up") : _tips.SetToolTip(down, "Move down") : _tips.SetToolTip(del, "Remove from the playlist")
                AddHandler add.Click, Sub(s, e) AddMovies()
                AddHandler playSel.Click, Sub(s, e) PlaySelected()
                AddHandler up.Click, Sub(s, e) MoveSelected(-1)
                AddHandler down.Click, Sub(s, e) MoveSelected(1)
                AddHandler del.Click, Sub(s, e)
                                          Dim it As PlaylistItem = TryCast(_playlist.SelectedItem, PlaylistItem)
                                          If it IsNot Nothing Then _host.RemoveItem(it.Id)
                                      End Sub
                AddHandler _playlist.DoubleClick, Sub(s, e) PlaySelected()
            Else
                tools.Controls.Add(_pickFileButton)
                AddHandler _pickFileButton.Click, Sub(s, e)
                                                      Dim it As PlaylistItem = _room.CurrentItem()
                                                      If it IsNot Nothing Then PickSyncFile(it)
                                                  End Sub
            End If
            _listPage.Controls.Add(_playlist)
            _listPage.Controls.Add(tools)
        End Sub

        Private Sub ShowTab(i As Integer)
            _peoplePage.Visible = (i = 0)
            _chatPage.Visible = (i = 1)
            _listPage.Visible = (i = 2)
            If i = 1 Then
                _chatInput.Focus()
                _tabs.SetBadge(1, False)
            End If
        End Sub

        ' ================================================================ starting

        Protected Overrides Sub OnLoad(e As EventArgs)
            MyBase.OnLoad(e)
            If _settings.WindowWidth < 960 AndAlso Not DemoMode Then
                ' first time: a comfortable size for this screen
                Dim wa As Rectangle = Screen.FromControl(Me).WorkingArea
                Size = New Size(Math.Min(wa.Width - 40, Theme.Px(Me, 1320)), Math.Min(wa.Height - 40, Theme.Px(Me, 800)))
                CenterToScreen()
            End If
        End Sub

        Protected Overrides Async Sub OnShown(e As EventArgs)
            MyBase.OnShown(e)
            FollowOverlay()
            If _host IsNot Nothing Then
                _tabs.SelectedIndex = 2
                AppendSystem("Room " & _room.Code & " is open. Add a movie in the Playlist, then click Invite and send the message to your friends.")
                If _host.Options.Password <> "" Then AppendSystem("Friends also need the room password.")
            Else
                _tabs.SelectedIndex = 1
                AppendSystem("You joined room " & _room.Code & ".")
            End If
            RefreshRoom()
            If DemoMode Then Return
            Try
                _player = New MpvPlayer()
                AddHandler _player.ClientMessage, Sub(args) SafeInvoke(Sub() OnPlayerMessage(args))
                AddHandler _player.FileLoaded, Sub() SafeInvoke(AddressOf OnFileLoaded)
                AddHandler _player.EndOfFile, Sub(reason) SafeInvoke(Sub() OnPlayerEnd(reason))
                AddHandler _player.Exited, Sub() SafeInvoke(AddressOf OnPlayerExited)
                Await _player.StartAsync(_video.Handle, _volume.Value)
                ApplySubtitleStyle()
            Catch ex As Exception
                Log.Write("mpv failed to start", ex)
                MessageBox.Show(Me, "The video player could not start: " & ex.Message & Environment.NewLine & Environment.NewLine &
                                "Try Settings > Update mpv player on the start screen.", "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
            _voice = New VoiceChat(_room)
            AddHandler _voice.TalkingChanged, Sub(t) SafeInvoke(Sub() _micButton.Active = t)
            _tick.Start()
            _pttTimer.Start()
        End Sub

        Private Sub HookRoom()
            AddHandler _room.RoomChanged, Sub() SafeInvoke(AddressOf RefreshRoom)
            AddHandler _room.PlaybackChanged, Sub() SafeInvoke(AddressOf OnPlaybackChanged)
            AddHandler _room.SubtitlesChanged, Sub() SafeInvoke(Sub() ApplySubtitles(force:=True))
            AddHandler _room.ChatReceived, Sub(n, t, isMe) SafeInvoke(Sub() OnChat(n, t, isMe))
            AddHandler _room.ReactionReceived, Sub(n, emo) SafeInvoke(Sub() _overlay.AddReaction(n, emo))
            AddHandler _room.ActivityReceived, Sub(t) SafeInvoke(Sub() OnActivity(t))
            AddHandler _room.VoiceReceived, Sub(id, data) OnVoice(id, data)
            AddHandler _room.Disconnected, Sub(reason) SafeInvoke(Sub() OnDisconnected(reason))
            AddHandler _room.StatusChanged, Sub(t) SafeInvoke(Sub() _netLabel.Text = t)
        End Sub

        Private Sub SafeInvoke(a As Action)
            If IsDisposed OrElse Disposing Then Return
            Try
                If InvokeRequired Then
                    BeginInvoke(a)
                Else
                    a()
                End If
            Catch ex As ObjectDisposedException
            Catch ex As InvalidOperationException
            End Try
        End Sub

        ' ================================================================ room events

        Private Sub RefreshRoom()
            Dim st As RoomState = _room.State()
            _lastBannerState = st          ' the banner must never show an older room than the lists
            Dim sel As Integer = _members.SelectedIndex
            _members.Room = st
            _members.MyId = _room.MyId
            _members.BeginUpdate()
            _members.Items.Clear()
            For Each m As Member In st.Members
                _members.Items.Add(m)
            Next
            If sel >= 0 AndAlso sel < _members.Items.Count Then _members.SelectedIndex = sel
            _members.EndUpdate()
            _tabs.SetTabText(0, "People (" & st.Members.Count & ")")

            Dim selItem As PlaylistItem = TryCast(_playlist.SelectedItem, PlaylistItem)
            _playlist.CurrentId = _room.CurrentPlayback().ItemId
            _playlist.BeginUpdate()
            _playlist.Items.Clear()
            For Each it As PlaylistItem In st.Playlist
                _playlist.Items.Add(it)
                If selItem IsNot Nothing AndAlso it.Id = selItem.Id Then _playlist.SelectedIndex = _playlist.Items.Count - 1
            Next
            _playlist.EndUpdate()

            _modeLabel.Text = If(st.Mode = RoomMode.Sync, "Sync mode · everyone plays their own copy", "Stream mode · the host sends the movie") &
                              If(st.HostOnly, " · host controls playback", "")
            If _host IsNot Nothing Then
                _readyCheckButton.Text = If(st.ReadyCheck, "Cancel check", "Ready check")
                SyncHostChecks()
            End If
            Dim mine As Member = st.FindMember(_room.MyId)
            _readyButton.Visible = st.ReadyCheck
            If mine IsNot Nothing Then
                _readyButton.Text = If(mine.Ready, "Ready!", "I'm ready")
                _readyButton.Kind = If(mine.Ready, ButtonStyle.Neutral, ButtonStyle.Primary)
                _readyButton.Invalidate()
            End If
            If _guest IsNot Nothing AndAlso st.Mode = RoomMode.Sync AndAlso mine IsNot Nothing Then
                Dim cur As Integer = _room.CurrentPlayback().ItemId
                Dim have As Boolean = cur >= 0 AndAlso _syncFiles.ContainsKey(cur)
                If mine.HasFile <> have Then
                    _hasFileReported = -1
                    SetHasFile(have)
                End If
            End If
            Dim controlsAllowed As Boolean = _host IsNot Nothing OrElse Not st.HostOnly
            _playButton.Enabled = controlsAllowed
            _seek.Enabled = controlsAllowed
            UpdateTitle()
        End Sub

        ''' <summary>Host check boxes follow the room (no event loop: only set when different).</summary>
        Private Sub SyncHostChecks()
            Dim st As RoomState = _room.State()
            If _hostOnlyCheck.Checked <> st.HostOnly Then _hostOnlyCheck.Checked = st.HostOnly
            If _autoPauseCheck.Checked <> st.AutoPause Then _autoPauseCheck.Checked = st.AutoPause
        End Sub

        Private Sub UpdateTitle()
            Dim it As PlaylistItem = _room.CurrentItem()
            _titleLabel.Text = If(it Is Nothing, "Room " & _room.Code, it.Title)
            Text = If(it Is Nothing, "MovieRoom", it.Title & " - MovieRoom")
        End Sub

        Private Sub OnPlaybackChanged()
            _playlist.CurrentId = _room.CurrentPlayback().ItemId
            _playlist.Invalidate()
            UpdateTitle()
            OnTick()
        End Sub

        Private Sub OnChat(name As String, text As String, isMe As Boolean)
            AppendChat(name, text, isMe)
            Dim chatVisible As Boolean = _side.Visible AndAlso _tabs.SelectedIndex = 1 AndAlso Not _fullscreen
            If Not chatVisible Then
                _tabs.SetBadge(1, True)
                If _settings.ShowChatOnVideo AndAlso Not isMe Then _overlay.AddToast(name, text, MemberList.AvatarColor(name))
            End If
        End Sub

        Private Sub OnActivity(text As String)
            AppendSystem(text)
            _overlay.AddToast("", text, Theme.Muted)
        End Sub

        Private Sub OnVoice(memberId As Integer, data As Byte())
            _voice?.Receive(memberId, data)
            SafeInvoke(Sub()
                           For Each o As Object In _members.Items
                               Dim m As Member = TryCast(o, Member)
                               If m IsNot Nothing AndAlso m.Id = memberId Then
                                   Dim wasSpeaking As Boolean = m.SpeakingUntil > DateTime.UtcNow
                                   m.SpeakingUntil = DateTime.UtcNow.AddMilliseconds(400)
                                   If Not wasSpeaking Then _members.Invalidate()
                               End If
                           Next
                       End Sub)
        End Sub

        Private Sub OnDisconnected(reason As String)
            If _leaving OrElse DemoMode Then Return
            _leaving = True
            _tick.Stop()
            MessageBox.Show(Me, reason, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Information)
            Close()
        End Sub

        ' ================================================================ chat log

        ''' <summary>Adds text at the end with its own font and colour (the caret is moved to the end before each part).</summary>
        Private Sub AppendPart(text As String, font As Font, color As Color)
            Dim rtb As RichTextBox = _chatLog
            rtb.SelectionStart = rtb.TextLength
            rtb.SelectionLength = 0
            rtb.SelectionFont = font
            rtb.SelectionColor = color
            rtb.AppendText(text)
        End Sub

        Private ReadOnly _italicSmall As New Font(Theme.SmallFont, FontStyle.Italic)

        Private Sub AppendChat(name As String, text As String, isMe As Boolean)
            If _chatLog.TextLength > 0 Then AppendPart(Environment.NewLine, Theme.SmallFont, Theme.Muted)
            AppendPart(name & "  ", Theme.UiBold, If(isMe, Theme.Muted, Theme.Blend(MemberList.AvatarColor(name), Color.White, 0.35)))
            AppendPart(DateTime.Now.ToString("HH:mm") & Environment.NewLine, Theme.SmallFont, Theme.Muted)
            AppendPart(text, Theme.UiFont, Theme.Text)
            TrimChat()
            _chatLog.ScrollToCaret()
        End Sub

        Private Sub AppendSystem(text As String)
            If _chatLog.TextLength > 0 Then AppendPart(Environment.NewLine, Theme.SmallFont, Theme.Muted)
            AppendPart("· " & text, _italicSmall, Theme.Muted)
            TrimChat()
            _chatLog.ScrollToCaret()
        End Sub

        ''' <summary>Keeps the log from growing forever.</summary>
        Private Sub TrimChat()
            Dim rtb As RichTextBox = _chatLog
            If rtb.Lines.Length <= 800 Then Return
            rtb.ReadOnly = False
            rtb.SelectionStart = 0
            rtb.SelectionLength = rtb.GetFirstCharIndexFromLine(300)
            rtb.SelectedText = ""
            rtb.ReadOnly = True
        End Sub

        Private Sub SendChat()
            Dim t As String = _chatInput.Text.Trim()
            If t = "" OrElse _chatInput.ForeColor = Theme.Muted Then Return
            _room.SendChat(t)
            _chatInput.Text = ""
        End Sub

        Private Shared Sub SetPlaceholder(t As TextBox, hint As String)
            Dim showHint As Action = Sub()
                                         If t.Text = "" AndAlso Not t.Focused Then
                                             t.ForeColor = Theme.Muted
                                             t.Text = hint
                                         End If
                                     End Sub
            AddHandler t.GotFocus, Sub(s, e)
                                       If t.ForeColor = Theme.Muted Then
                                           t.Text = ""
                                           t.ForeColor = Theme.Text
                                       End If
                                   End Sub
            AddHandler t.LostFocus, Sub(s, e) showHint()
            showHint()
        End Sub

        ' ================================================================ the sync loop

        Private Sub OnTick()
            _ticks += 1
            Dim pb As Playback = _room.CurrentPlayback()
            Dim item As PlaylistItem = _room.CurrentItem()
            Dim st As RoomState = Nothing
            If _ticks Mod 5 = 0 OrElse item Is Nothing OrElse _lastBannerState Is Nothing Then st = _room.State()

            ' 1. load the room's current movie
            If _player IsNot Nothing AndAlso _player.IsRunning Then
                If item Is Nothing Then
                    If _loadedItemId <> -1 Then
                        _player.StopPlayback()
                        _loadedItemId = -1
                        _fileReady = False
                    End If
                ElseIf item.Id <> _loadedItemId Then
                    LoadItem(item)
                ElseIf _fileReady Then
                    Follow(pb, item)
                End If
                ReportBuffering(item)
            End If

            ' 2. the controls
            Dim dur As Double = If(_player IsNot Nothing AndAlso _player.Duration > 0, _player.Duration, If(item IsNot Nothing, item.Duration, 0))
            Dim pos As Double = If(item Is Nothing, 0, Math.Min(_room.ExpectedPosition(), If(dur > 0, dur, Double.MaxValue)))
            If Not _seek.IsDragging Then _seek.SetValues(dur, pos, If(_player IsNot Nothing, Math.Max(pos, _player.CacheEnd), 0))
            _timeLabel.Text = SyncMath.FormatTime(pos) & " / " & SyncMath.FormatTime(dur)
            Dim showPause As Boolean = pb.Playing
            Dim glyph As String = If(showPause, Theme.IcoPause, Theme.IcoPlay)
            If _playButton.Glyph <> glyph Then _playButton.Glyph = glyph : _playButton.Invalidate()
            _overlay.Banner = BannerText(pb, item, st)

            ' 3. housekeeping
            If _ticks Mod 3 = 0 Then FollowOverlay()
            If _ticks Mod 25 = 0 Then
                _host?.CheckTimeouts()
                If _guest IsNot Nothing Then _netLabel.Text = "Connected · " & _guest.PingMs & " ms"
                _members.Invalidate()
            End If
        End Sub

        Private _lastBannerState As RoomState
        Private Function BannerText(pb As Playback, item As PlaylistItem, st As RoomState) As String
            If st IsNot Nothing Then _lastBannerState = st
            st = _lastBannerState
            If item Is Nothing Then
                Return If(_host IsNot Nothing, "Add a movie in the Playlist to start", "Waiting for the host to pick a movie")
            End If
            If st Is Nothing Then Return ""
            If _guest IsNot Nothing AndAlso st.Mode = RoomMode.Sync AndAlso Not _syncFiles.ContainsKey(item.Id) Then
                Return "Choose your copy of " & item.Title & " (Playlist tab)"
            End If
            If st.ReadyCheck Then
                Dim ready As Integer = st.Members.Where(Function(m) m.Ready).Count()
                Return "Ready check: " & ready & " of " & st.Members.Count & " ready"
            End If
            If pb.Reason = "buffering" Then
                Dim who As List(Of String) = st.Members.Where(Function(m) m.Buffering).Select(Function(m) m.Name).ToList()
                Return If(who.Count = 0, "Loading...", "Waiting for " & String.Join(", ", who) & "...")
            End If
            Return ""
        End Function

        Private Sub LoadItem(item As PlaylistItem)
            Dim source As String = Nothing
            If _host IsNot Nothing Then
                source = item.LocalPath
            ElseIf _guest IsNot Nothing Then
                If _room.State().Mode = RoomMode.Stream Then
                    source = _guest.StreamUrl(item)
                Else
                    Dim mine As String = Nothing
                    If Not _syncFiles.TryGetValue(item.Id, mine) Then
                        If _autoMatchTried.Add(item.Id) Then mine = TryAutoMatch(item)
                        If mine Is Nothing Then
                            SetHasFile(False)
                            _pickFileButton.Visible = True
                            If _askedForFile.Add(item.Id) Then
                                _tabs.SelectedIndex = 2
                                BeginInvoke(Sub() PickSyncFile(item))
                            End If
                            Return
                        End If
                    End If
                    source = mine
                    _pickFileButton.Visible = False
                    SetHasFile(True)
                End If
            End If
            If source Is Nothing Then Return
            If _bufferingReported Then
                _bufferingReported = False          ' the host forgets loading states when a movie starts: report again
                _bufferingSinceMs = -1
            End If
            _loadedItemId = item.Id
            _loadedSource = source
            _fileReady = False
            _appliedSubsVersion = -1
            _endedItemId = -1
            _player.LoadFile(source)
            _player.SetPause(True)
            Log.Write("Loading item " & item.Id & " (" & item.Title & ")")
        End Sub

        Private Sub OnFileLoaded()
            If _loadedItemId < 0 Then Return
            _fileReady = True
            ApplySubtitles(force:=True)
            If _host IsNot Nothing AndAlso _player.Duration > 0 Then _host.SetDuration(_loadedItemId, _player.Duration)
            OnTick()
        End Sub

        ''' <summary>Keeps this player on the room's clock.</summary>
        Private Sub Follow(pb As Playback, item As PlaylistItem)
            If Not _room.ClockReady Then Return
            If _host IsNot Nothing AndAlso _player.Duration > 0 AndAlso Math.Abs(item.Duration - _player.Duration) > 0.5 Then _host.SetDuration(item.Id, _player.Duration)
            Dim dur As Double = _player.Duration
            Dim expected As Double = _room.ExpectedPosition()
            If dur > 0 Then expected = Math.Min(expected, dur - 0.05)

            ' the end: the host moves on to the next movie
            If pb.Playing AndAlso dur > 0 AndAlso _room.ExpectedPosition() >= dur - 0.25 Then
                If _host IsNot Nothing AndAlso _endedItemId <> item.Id Then
                    _endedItemId = item.Id
                    _host.ItemEnded(item.Id)
                End If
                Return
            End If

            Dim wantPause As Boolean = Not pb.Playing
            If _player.Paused <> wantPause Then _player.SetPause(wantPause)
            If _player.Seeking Then Return
            Dim now As Long = Room.LocalMs()
            Dim d As SyncDecision = SyncMath.Decide(expected, _player.CurrentPosition(), pb.Playing)
            If d.Seek Then
                If now - _lastSeekMs > 1500 Then
                    _lastSeekMs = now
                    _player.SetSpeed(1.0)
                    _player.Seek(d.SeekTo)
                End If
            Else
                _player.SetSpeed(d.Speed)
            End If
        End Sub

        ''' <summary>Tells the room when this player is loading (debounced so short hiccups don't pause everyone).</summary>
        Private Sub ReportBuffering(item As PlaylistItem)
            Dim now As Long = Room.LocalMs()
            Dim buffering As Boolean = item IsNot Nothing AndAlso _loadedItemId = item.Id AndAlso (Not _fileReady OrElse _player.PausedForCache)
            If buffering Then
                _notBufferingSinceMs = -1
                If _bufferingSinceMs < 0 Then _bufferingSinceMs = now
                If Not _bufferingReported AndAlso now - _bufferingSinceMs > 700 Then
                    _bufferingReported = True
                    _room.ReportBuffering(True)
                End If
            Else
                _bufferingSinceMs = -1
                If _notBufferingSinceMs < 0 Then _notBufferingSinceMs = now
                If _bufferingReported AndAlso now - _notBufferingSinceMs > 400 Then
                    _bufferingReported = False
                    _room.ReportBuffering(False)
                End If
            End If
        End Sub

        Private Sub OnPlayerEnd(reason As String)
            If reason = "error" Then
                AppendSystem("The player could not open this movie.")
                Log.Write("mpv end-file error for " & _loadedSource)
            End If
        End Sub

        Private Sub OnPlayerExited()
            If _leaving Then Return
            AppendSystem("The video player stopped unexpectedly. Leave and join again to restart it.")
        End Sub

        Private Sub OnPlayerMessage(args As String())
            If args.Length < 2 OrElse args(0) <> "mr" Then Return
            Select Case args(1)
                Case "click"
                    _clickTimer.Stop()
                    _clickTimer.Start()
                Case "dblclick"
                    _clickTimer.Stop()
                    ToggleFullscreen()
                Case "rclick" : ShowSubtitleMenu()
                Case "wheel" : _volume.Value += If(args.Length > 2 AndAlso args(2) = "up", 5, -5)
                Case "key" : If args.Length > 2 Then HandleKey(args(2))
            End Select
        End Sub

        Private Function HandleKey(k As String) As Boolean
            Select Case k
                Case "space" : If _playButton.Enabled Then _room.Command("toggle")
                Case "f" : ToggleFullscreen()
                Case "esc" : If _fullscreen Then ToggleFullscreen() Else Return False
                Case "left" : If _seek.Enabled Then _room.Command("seek", Math.Max(0, _room.ExpectedPosition() - 10))
                Case "right" : If _seek.Enabled Then _room.Command("seek", _room.ExpectedPosition() + 10)
                Case "up" : _volume.Value += 5
                Case "down" : _volume.Value -= 5
                Case "m" : ToggleMute()
                Case "enter"
                    If Not _side.Visible Then ToggleSidePanel()
                    _tabs.SelectedIndex = 1
                    _chatInput.Focus()
                Case Else : Return False
            End Select
            Return True
        End Function

        Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
            If TypeOf ActiveControl Is TextBoxBase OrElse TypeOf ActiveControl Is ComboBox Then Return MyBase.ProcessCmdKey(msg, keyData)
            ' lists keep their arrow keys, buttons keep Enter
            If TypeOf ActiveControl Is ListBox AndAlso (keyData = Keys.Up OrElse keyData = Keys.Down) Then Return MyBase.ProcessCmdKey(msg, keyData)
            If keyData = Keys.Enter AndAlso (TypeOf ActiveControl Is FlatButton OrElse TypeOf ActiveControl Is ListBox) Then Return MyBase.ProcessCmdKey(msg, keyData)
            Dim name As String = Nothing
            Select Case keyData
                Case Keys.Space : name = "space"
                Case Keys.F : name = "f"
                Case Keys.F11 : name = "f"
                Case Keys.Escape : name = "esc"
                Case Keys.Left : name = "left"
                Case Keys.Right : name = "right"
                Case Keys.Up : name = "up"
                Case Keys.Down : name = "down"
                Case Keys.M : name = "m"
                Case Keys.Enter : name = "enter"
            End Select
            If name IsNot Nothing AndAlso keyData <> PttKeyCode() AndAlso HandleKey(name) Then Return True
            Return MyBase.ProcessCmdKey(msg, keyData)
        End Function

        ' ================================================================ subtitles

        Private Sub ApplySubtitles(force As Boolean)
            If _player Is Nothing OrElse Not _fileReady Then Return
            Dim subs As SubtitleState = _room.Subtitles()
            If Not force AndAlso subs.Version = _appliedSubsVersion Then Return
            _appliedSubsVersion = subs.Version
            _player.RemoveExternalSubtitles()
            Select Case subs.Kind
                Case "file"
                    Try
                        Dim f As String = Path.Combine(AppPaths.TempFolder(), subs.Version & "-" & FileTools.SafeFileName(Path.GetFileNameWithoutExtension(subs.Name)) & "." & FileTools.SafeFileName(subs.Format))
                        File.WriteAllText(f, subs.Content, New System.Text.UTF8Encoding(True))
                        _player.AddSubtitleFile(f, subs.Name)
                    Catch ex As Exception
                        Log.Write("Could not load the shared subtitles", ex)
                        AppendSystem("The subtitles could not be shown: " & ex.Message)
                    End Try
                Case "track"
                    _player.SelectSubtitle(subs.TrackId)
                Case Else
                    _player.SelectSubtitle(0)
            End Select
            _ccButton.Active = (subs.Kind <> "none")
            _ccButton.Invalidate()
        End Sub

        Private Sub ApplySubtitleStyle()
            If _player Is Nothing Then Return
            Dim s As SubtitleStyle = _settings.Subtitles
            _player.SetProperty("sub-font-size", s.FontSize)
            _player.SetProperty("sub-color", s.TextColor)
            _player.SetProperty("sub-outline-color", s.OutlineColor)
            _player.SetProperty("sub-border-color", s.OutlineColor)       ' older mpv name
            _player.SetProperty("sub-outline-size", s.OutlineSize)
            _player.SetProperty("sub-border-size", s.OutlineSize)         ' older mpv name
            _player.SetProperty("sub-bold", s.Bold)
            _player.SetProperty("sub-pos", s.Position)
            _player.SetProperty("sub-delay", s.Delay)
            _player.SetProperty("sub-border-style", If(s.Background, "opaque-box", "outline-and-shadow"))
            _player.SetProperty("sub-back-color", If(s.Background, "#C0000000", "#00000000"))
            _player.SetProperty("sub-ass-override", If(s.OverrideStyled, "force", "scale"))
        End Sub

        Private Sub ShowSubtitleMenu()
            Dim menu As New ContextMenuStrip() With {.Renderer = New DarkMenuRenderer(), .ShowImageMargin = False, .ShowCheckMargin = True}
            Dim subs As SubtitleState = _room.Subtitles()
            If _host IsNot Nothing Then
                Dim load As New ToolStripMenuItem("Load a subtitle file for everyone...")
                AddHandler load.Click, Sub(s, e) LoadSubtitleFile()
                menu.Items.Add(load)
                Dim tracks = If(_player IsNot Nothing, _player.SubtitleTracks(), New List(Of (Id As Integer, Label As String)))
                If tracks.Count > 0 Then
                    menu.Items.Add(New ToolStripSeparator())
                    menu.Items.Add(New ToolStripMenuItem("Subtitles inside the movie:") With {.Enabled = False})
                    For Each t In tracks
                        Dim id As Integer = t.Id, label As String = t.Label
                        Dim mi As New ToolStripMenuItem(label) With {.Checked = (subs.Kind = "track" AndAlso subs.TrackId = id)}
                        AddHandler mi.Click, Sub(s, e) _host.SetSubtitleTrack(id, label)
                        menu.Items.Add(mi)
                    Next
                End If
                If subs.Kind = "file" Then menu.Items.Add(New ToolStripMenuItem(subs.Name) With {.Checked = True, .Enabled = False})
                menu.Items.Add(New ToolStripSeparator())
                Dim off As New ToolStripMenuItem("Off") With {.Checked = (subs.Kind = "none")}
                AddHandler off.Click, Sub(s, e) _host.SubtitlesOff()
                menu.Items.Add(off)
            Else
                Dim cur As String = If(subs.Kind = "none", "The host has no subtitles on", "Showing: " & subs.Name)
                menu.Items.Add(New ToolStripMenuItem(cur) With {.Enabled = False})
            End If
            menu.Items.Add(New ToolStripSeparator())
            Dim style As New ToolStripMenuItem("My subtitle style (size, colour, timing)...")
            AddHandler style.Click, Sub(s, e) EditSubtitleStyle()
            menu.Items.Add(style)
            Dim settingsItem As New ToolStripMenuItem("Settings...")
            AddHandler settingsItem.Click, Sub(s, e)
                                               Using d As New SettingsDialog()
                                                   d.ShowDialog(Me)
                                               End Using
                                               _tips.SetToolTip(_micButton, "Hold to talk (or hold " & PttLabel() & ")")
                                           End Sub
            menu.Items.Add(settingsItem)
            _menuOpen = True
            AddHandler menu.Closed, Sub(s, e)
                                        _menuOpen = False
                                        BeginInvoke(Sub() menu.Dispose())
                                    End Sub
            menu.Show(_ccButton, New Point(_ccButton.Width - menu.PreferredSize.Width, -menu.PreferredSize.Height))
        End Sub

        Private Sub LoadSubtitleFile()
            Using d As New OpenFileDialog() With {.Title = "Subtitles for everyone", .Filter = "Subtitles (*.srt;*.ass;*.ssa;*.vtt;*.sub)|*.srt;*.ass;*.ssa;*.vtt;*.sub|All files|*.*"}
                Dim it As PlaylistItem = _room.CurrentItem()
                If it IsNot Nothing AndAlso it.LocalPath <> "" Then d.InitialDirectory = Path.GetDirectoryName(it.LocalPath)
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                Try
                    _host.SetSubtitleFile(d.FileName, _settings.Subtitles.CodePage)
                Catch ex As Exception
                    MessageBox.Show(Me, "The subtitles could not be loaded: " & ex.Message, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End Try
            End Using
        End Sub

        Private Sub EditSubtitleStyle()
            Using d As New SubtitleStyleDialog(_settings.Subtitles)
                d.LivePreview = Sub(s) ApplySubtitleStyle()
                d.ShowDialog(Me)
            End Using
            ApplySubtitleStyle()
        End Sub

        ' ================================================================ playlist

        Private Sub AddMovies()
            Using d As New OpenFileDialog() With {.Title = "Add movies", .Multiselect = True,
                                                  .Filter = "Videos|" & String.Join(";", FileTools.VideoExtensions.Select(Function(x) "*" & x)) & "|All files|*.*"}
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                AddFilesAsync(d.FileNames)
            End Using
        End Sub

        Private Async Sub AddFilesAsync(paths As IEnumerable(Of String))
            Dim list As List(Of String) = paths.ToList()
            Cursor = Cursors.WaitCursor
            Try
                ' Sync mode reads a few MB of each file for its fingerprint: off the UI thread
                Await Task.Run(Sub() _host.AddFiles(list))
            Finally
                Cursor = Cursors.Default
            End Try
        End Sub

        Private Sub PlaySelected()
            Dim it As PlaylistItem = TryCast(_playlist.SelectedItem, PlaylistItem)
            If it IsNot Nothing Then _host.PlayItem(it.Id)
        End Sub

        Private Sub MoveSelected(delta As Integer)
            Dim it As PlaylistItem = TryCast(_playlist.SelectedItem, PlaylistItem)
            If it IsNot Nothing Then _host.MoveItem(it.Id, delta)
        End Sub

        Protected Overrides Sub OnDragEnter(e As DragEventArgs)
            If _host IsNot Nothing AndAlso e.Data.GetDataPresent(DataFormats.FileDrop) Then e.Effect = DragDropEffects.Copy
            MyBase.OnDragEnter(e)
        End Sub

        Protected Overrides Sub OnDragDrop(e As DragEventArgs)
            MyBase.OnDragDrop(e)
            If _host Is Nothing Then Return
            Dim files As String() = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If files Is Nothing Then Return
            Dim subsFile As String = files.FirstOrDefault(Function(f) FileTools.SubtitleExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            Dim videos As List(Of String) = files.Where(Function(f) Not FileTools.SubtitleExtensions.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList()
            If videos.Count > 0 Then AddFilesAsync(videos)
            If subsFile IsNot Nothing Then
                Try
                    _host.SetSubtitleFile(subsFile, _settings.Subtitles.CodePage)
                Catch ex As Exception
                    MessageBox.Show(Me, ex.Message, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End Try
            End If
        End Sub

        Private Sub SetHasFile(v As Boolean)
            Dim n As Integer = If(v, 1, 0)
            If _hasFileReported = n Then Return
            _hasFileReported = n
            _room.ReportHasFile(v)
        End Sub

        ''' <summary>Sync mode: a file with the same name and size next to the last file this guest picked.</summary>
        Private Function TryAutoMatch(item As PlaylistItem) As String
            If _lastFolder = "" Then Return Nothing
            Try
                Dim f As String = Path.Combine(_lastFolder, item.Title)
                If File.Exists(f) AndAlso New FileInfo(f).Length = item.Size AndAlso FileTools.Fingerprint(f) = item.Fingerprint Then
                    _syncFiles(item.Id) = f
                    Return f
                End If
            Catch
            End Try
            Return Nothing
        End Function

        Private Async Sub PickSyncFile(item As PlaylistItem)
            Using d As New OpenFileDialog() With {.Title = "Choose your copy of " & item.Title, .FileName = item.Title,
                                                  .Filter = "Videos|" & String.Join(";", FileTools.VideoExtensions.Select(Function(x) "*" & x)) & "|All files|*.*"}
                If _lastFolder <> "" Then d.InitialDirectory = _lastFolder
                If d.ShowDialog(Me) <> DialogResult.OK Then Return
                Dim path As String = d.FileName
                Dim fp As String = ""
                Dim size As Long = New FileInfo(path).Length
                Try
                    fp = Await Task.Run(Function() FileTools.Fingerprint(path))
                Catch ex As Exception
                    MessageBox.Show(Me, "The file can't be read: " & ex.Message, "MovieRoom", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return
                End Try
                If fp <> item.Fingerprint Then
                    Dim why As String = If(size <> item.Size, "It has a different size than the host's file", "Its content is different from the host's file")
                    If MessageBox.Show(Me, why & ", so it may be another version (other cut, other frame rate) and drift out of sync." &
                                       Environment.NewLine & Environment.NewLine & "Use it anyway?", "MovieRoom", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) <> DialogResult.Yes Then Return
                End If
                _syncFiles(item.Id) = path
                _lastFolder = IO.Path.GetDirectoryName(path)
                _loadedItemId = -1           ' load on the next tick
                OnTick()
            End Using
        End Sub

        ' ================================================================ volume, voice, window

        Private Sub VolumeChanged()
            _settings.Volume = _volume.Value
            If _player IsNot Nothing Then _player.SetVolume(_volume.Value)
            If _muted AndAlso _volume.Value > 0 Then ToggleMute()
            _muteButton.Glyph = If(_muted OrElse _volume.Value = 0, Theme.IcoMute, Theme.IcoVolume)
            _muteButton.Invalidate()
        End Sub

        Private Sub ToggleMute()
            _muted = Not _muted
            _player?.SetMute(_muted)
            _muteButton.Glyph = If(_muted OrElse _volume.Value = 0, Theme.IcoMute, Theme.IcoVolume)
            _muteButton.Invalidate()
        End Sub

        Private Shared Function PttKeyCode() As Keys
            Return SettingsDialog.PttKey(AppSettings.Current.PushToTalkKey)
        End Function

        Private Shared Function PttLabel() As String
            Dim k As String = AppSettings.Current.PushToTalkKey
            Return If(k.StartsWith("XButton"), "mouse side button " & k.Substring(7), k)
        End Function

        <DllImport("user32.dll")>
        Private Shared Function GetAsyncKeyState(vKey As Integer) As Short
        End Function
        <DllImport("user32.dll")>
        Private Shared Function GetForegroundWindow() As IntPtr
        End Function

        ''' <summary>The talk key works while MovieRoom is the active window, also when the video has the focus.</summary>
        Private Sub PollPushToTalk()
            If _fullscreen Then AutoHideControls()
            Dim down As Boolean = False
            If GetForegroundWindow() = Handle AndAlso Not (TypeOf ActiveControl Is TextBoxBase AndAlso ActiveControl.Focused) Then
                down = (GetAsyncKeyState(CInt(PttKeyCode())) And &H8000S) <> 0
            End If
            If down <> _pttHeld Then
                _pttHeld = down
                UpdateTalking()
            End If
        End Sub

        Private Sub UpdateTalking()
            If _voice Is Nothing Then Return
            If _pttHeld OrElse _micHeld Then
                If Not _voice.Talking AndAlso Not _voice.StartTalking(_settings.MicDevice) Then
                    _micHeld = False
                    _pttHeld = False
                    AppendSystem("No microphone was found.")
                End If
            Else
                _voice.StopTalking()
            End If
        End Sub

        Private Sub ToggleReady()
            Dim mine As Member = _room.State().FindMember(_room.MyId)
            _room.SetReady(mine Is Nothing OrElse Not mine.Ready)
        End Sub

        Private Sub ToggleSidePanel()
            _side.Visible = Not _side.Visible
            _sideSplit.Visible = _side.Visible
            _settings.SidePanelVisible = _side.Visible
            FollowOverlay()
        End Sub

        Private Sub ToggleFullscreen()
            If Not _fullscreen Then
                _prevState = WindowState
                _prevBounds = If(WindowState = FormWindowState.Normal, Bounds, RestoreBounds)
                _fullscreen = True
                _top.Visible = False
                _side.Visible = False
                _sideSplit.Visible = False
                FormBorderStyle = FormBorderStyle.None
                WindowState = FormWindowState.Normal
                Bounds = Screen.FromControl(Me).Bounds
                _fullButton.Glyph = Theme.IcoExitFull
                ' the bar floats over the picture and stays hidden until the mouse goes to the bottom
                _bar.Visible = False
                _bar.Dock = DockStyle.None
                _barLeftMs = -1
            Else
                _fullscreen = False
                FormBorderStyle = FormBorderStyle.Sizable
                Bounds = _prevBounds
                WindowState = _prevState
                _top.Visible = True
                _side.Visible = _settings.SidePanelVisible
                _sideSplit.Visible = _side.Visible
                _bar.Dock = DockStyle.Bottom
                _bar.Visible = True
                _fullButton.Glyph = Theme.IcoFullScreen
            End If
            _fullButton.Invalidate()
            FollowOverlay()
        End Sub

        Private _barLeftMs As Long = -1
        Private _menuOpen As Boolean

        ''' <summary>
        ''' Full screen: the control bar shows while the mouse is at the bottom of the screen (or on the bar, or a menu
        ''' from it is open) and hides shortly after it leaves. It floats over the picture, so the video doesn't jump.
        ''' </summary>
        Private Sub AutoHideControls()
            Dim p As Point = Cursor.Position
            Dim area As Rectangle = _main.RectangleToScreen(_main.ClientRectangle)
            Dim zoneTop As Integer = area.Bottom - _bar.Height - Theme.Px(Me, 24)
            Dim inZone As Boolean = area.Contains(p) AndAlso p.Y >= zoneTop
            Dim keep As Boolean = inZone OrElse _seek.IsDragging OrElse _menuOpen OrElse _volume.Capture OrElse _micHeld
            Dim now As Long = Room.LocalMs()
            If keep Then
                _barLeftMs = -1
                If Not _bar.Visible Then
                    _bar.Bounds = New Rectangle(0, _main.ClientSize.Height - _bar.Height, _main.ClientSize.Width, _bar.Height)
                    _bar.Visible = True
                    _bar.BringToFront()
                End If
            ElseIf _bar.Visible Then
                If _barLeftMs < 0 Then _barLeftMs = now
                If now - _barLeftMs > 700 Then
                    _bar.Visible = False
                    _barLeftMs = -1
                End If
            End If
        End Sub

        Private Sub FollowOverlay()
            If Not IsHandleCreated OrElse _overlay.IsDisposed Then Return
            If WindowState = FormWindowState.Minimized Then
                If _overlay.Visible Then _overlay.Hide()
                Return
            End If
            ' size it first, so it never flashes at the wrong place
            _overlay.FollowBounds(_video.RectangleToScreen(_video.ClientRectangle))
            If Not _overlay.Visible AndAlso Visible Then _overlay.Show(Me)
        End Sub

        Protected Overrides Sub OnMove(e As EventArgs)
            MyBase.OnMove(e)
            FollowOverlay()
        End Sub

        Protected Overrides Sub OnResize(e As EventArgs)
            MyBase.OnResize(e)
            FollowOverlay()
        End Sub

        Private Sub CopyText(text As String, done As String)
            Try
                Clipboard.SetText(text)
                _overlay.AddToast("", done, Theme.Green)
            Catch ex As Exception
                Log.Write("Clipboard failed", ex)
            End Try
        End Sub

        Private Sub CopyInvite()
            Dim lines As New List(Of String) From {
                "Watch a movie with me in MovieRoom!",
                "Room code: " & _room.Code}
            If _host IsNot Nothing AndAlso _host.Options.Password <> "" Then lines.Add("(I'll tell you the password separately.)")
            If _host IsNot Nothing Then
                lines.Add("")
                lines.Add("If the code doesn't work, paste this whole line into Join instead:")
                lines.Add(_host.InviteText())
            End If
            lines.Add("")
            lines.Add("Get MovieRoom: " & Updater.ReleasesPage)
            CopyText(String.Join(Environment.NewLine, lines), "Invite copied: paste it to your friends")
        End Sub

        Private Sub LeaveRoom()
            Dim q As String = If(_host IsNot Nothing, "Close the room for everyone?", "Leave the room?")
            If MessageBox.Show(Me, q, "MovieRoom", MessageBoxButtons.YesNo, MessageBoxIcon.Question) = DialogResult.Yes Then Close()
        End Sub

        Protected Overrides Sub OnFormClosing(e As FormClosingEventArgs)
            If Not _leaving AndAlso e.CloseReason = CloseReason.UserClosing AndAlso _host IsNot Nothing AndAlso Not DemoMode AndAlso _room.State().Members.Count > 1 Then
                If MessageBox.Show(Me, "Close the room for everyone?", "MovieRoom", MessageBoxButtons.YesNo, MessageBoxIcon.Question) <> DialogResult.Yes Then
                    e.Cancel = True
                    Return
                End If
            End If
            _leaving = True
            MyBase.OnFormClosing(e)
        End Sub

        Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
            _tick.Stop()
            _pttTimer.Stop()
            If Not _fullscreen AndAlso WindowState = FormWindowState.Normal Then
                _settings.WindowWidth = Width
                _settings.WindowHeight = Height
            End If
            _settings.Save()
            Try
                _voice?.Dispose()
            Catch
            End Try
            Try
                _player?.Dispose()
            Catch
            End Try
            Try
                If Not DemoMode Then _room.Close()
            Catch ex As Exception
                Log.Write("Closing the room failed", ex)
            End Try
            _overlay.Close()
            _clickTimer.Dispose()
            ' subtitle files received in this room
            Try
                For Each f As String In Directory.GetFiles(AppPaths.TempFolder())
                    File.Delete(f)
                Next
            Catch
            End Try
            MyBase.OnFormClosed(e)
        End Sub

        ' ================================================================ GUI check

        ''' <summary>Screenshot helper: shows a chat/activity/reaction sample on the overlay picture.</summary>
        Public Sub AddDemoContent()
            AppendChat("Maria", "Popcorn ready! 🍿", False)
            AppendChat(_room.MyName, "Starting in a minute", True)
            AppendSystem("Nikos joined")
            AppendSystem("Maria paused at 1:02:14")
            _overlay.AddToast("Nikos", "This scene is amazing", MemberList.AvatarColor("Nikos"))
            _overlay.AddToast("", "Maria pressed play at 1:02:14", Theme.Muted)
            _overlay.AddReaction("Maria", Room.Reactions(0))
            _overlay.AddReaction("Nikos", Room.Reactions(1))
            _seek.SetValues(6534, 3734, 3900)
            _timeLabel.Text = "1:02:14 / 1:48:54"
            _playButton.Glyph = Theme.IcoPause
            _ccButton.Active = True
        End Sub

        ''' <summary>Screenshot helper: full screen with the control bar showing (as when the mouse is at the bottom).</summary>
        Public Sub ShowFullscreenForScreenshot()
            If Not _fullscreen Then ToggleFullscreen()
            _bar.Bounds = New Rectangle(0, _main.ClientSize.Height - _bar.Height, _main.ClientSize.Width, _bar.Height)
            _bar.Visible = True
            _bar.BringToFront()
        End Sub

        ''' <summary>Screenshot helper: one pass of the sync loop (updates the banner and the controls).</summary>
        Public Sub RefreshNow()
            OnTick()
        End Sub

        Public Sub RenderOverlayInto(bmp As Bitmap)
            ' the picture is of the whole window (title bar included), so measure from the window's corner
            Dim r As Rectangle = _video.RectangleToScreen(_video.ClientRectangle)
            Dim area As New Rectangle(r.X - Left, r.Y - Top, r.Width, r.Height)
            If _fullscreen AndAlso _bar.Visible Then area.Height -= _bar.Height       ' the bar floats over the picture
            Using g As Graphics = Graphics.FromImage(bmp)
                ' a stand-in for the movie picture
                Using b As New LinearGradientBrush(area, Color.FromArgb(28, 44, 70), Color.FromArgb(8, 10, 16), LinearGradientMode.Vertical)
                    g.FillRectangle(b, area)
                End Using
                Using f As New Font("Segoe UI", 22.0F, FontStyle.Bold), pen As New Pen(Color.Black, 5) With {.LineJoin = LineJoin.Round}, path As New GraphicsPath()
                    Dim t As String = "Where were you last night?"
                    path.AddString(t, f.FontFamily, CInt(f.Style), 30, New PointF(0, 0), StringFormat.GenericDefault)
                    Dim bb As RectangleF = path.GetBounds()
                    Using m As New Matrix()
                        m.Translate(area.X + (area.Width - bb.Width) / 2 - bb.X, area.Bottom - 70 - bb.Y)
                        path.Transform(m)
                    End Using
                    g.SmoothingMode = SmoothingMode.AntiAlias
                    g.DrawPath(pen, path)
                    g.FillPath(Brushes.White, path)
                End Using
                _overlay.RenderInto(g, area)
            End Using
        End Sub
    End Class

    ''' <summary>The playlist: title, size, length; the current movie is marked.</summary>
    Public Class PlaylistBox
        Inherits ListBox
        Public Property CurrentId As Integer = -1

        Protected Overrides Sub OnHandleCreated(e As EventArgs)
            MyBase.OnHandleCreated(e)
            ItemHeight = Theme.Px(Me, 54)
        End Sub

        Public Sub New()
            DrawMode = DrawMode.OwnerDrawFixed
            ItemHeight = 54
            BorderStyle = BorderStyle.None
            BackColor = Theme.Surface
            ForeColor = Theme.Text
            IntegralHeight = False
        End Sub

        Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
            If e.Index < 0 OrElse e.Index >= Items.Count Then Return
            Dim it As PlaylistItem = TryCast(Items(e.Index), PlaylistItem)
            Dim g As Graphics = e.Graphics
            g.SmoothingMode = SmoothingMode.AntiAlias
            Dim selected As Boolean = (e.State And DrawItemState.Selected) = DrawItemState.Selected
            Using b As New SolidBrush(If(selected, Theme.Surface3, BackColor))
                g.FillRectangle(b, e.Bounds)
            End Using
            If it Is Nothing Then Return
            Dim r As Rectangle = e.Bounds
            Dim k As Func(Of Integer, Integer) = Function(v) Theme.Px(Me, v)
            Dim current As Boolean = (it.Id = CurrentId)
            If current Then
                Using b As New SolidBrush(Theme.Red)
                    g.FillRectangle(b, r.X, r.Y + k(8), k(3), r.Height - k(16))
                End Using
            End If
            Dim glyph As String = If(current, Theme.IcoPlay, (e.Index + 1).ToString())
            TextRenderer.DrawText(g, glyph, If(current, Theme.IconFont, Theme.SmallFont), New Rectangle(r.X + k(10), r.Y, k(26), r.Height), If(current, Theme.Red, Theme.Muted),
                                  TextFormatFlags.VerticalCenter Or TextFormatFlags.HorizontalCenter)
            TextRenderer.DrawText(g, it.Title, If(current, Theme.UiBold, Theme.UiFont), New Rectangle(r.X + k(42), r.Y + k(7), r.Width - k(54), k(22)), Theme.Text,
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
            Dim info As String = FormatSize(it.Size) & If(it.Duration > 0, " · " & SyncMath.FormatTime(it.Duration), "")
            TextRenderer.DrawText(g, info, Theme.SmallFont, New Rectangle(r.X + k(42), r.Y + k(29), r.Width - k(54), k(18)), Theme.Muted,
                                  TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPadding Or TextFormatFlags.VerticalCenter)
        End Sub

        Public Shared Function FormatSize(bytes As Long) As String
            If bytes >= 1L << 30 Then Return (bytes / CDbl(1L << 30)).ToString("0.0") & " GB"
            If bytes >= 1L << 20 Then Return (bytes / CDbl(1L << 20)).ToString("0") & " MB"
            Return Math.Max(1, bytes \ 1024).ToString() & " KB"
        End Function
    End Class

    ''' <summary>Dark menus.</summary>
    Public Class DarkMenuRenderer
        Inherits ToolStripProfessionalRenderer

        Public Sub New()
            MyBase.New(New DarkColors())
        End Sub

        Protected Overrides Sub OnRenderItemText(e As ToolStripItemTextRenderEventArgs)
            e.TextColor = If(e.Item.Enabled, Theme.Text, Theme.Muted)
            MyBase.OnRenderItemText(e)
        End Sub

        Protected Overrides Sub OnRenderItemCheck(e As ToolStripItemImageRenderEventArgs)
            TextRenderer.DrawText(e.Graphics, Theme.IcoCheck, Theme.IconFont, e.ImageRectangle, Theme.Text, TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter)
        End Sub

        Private Class DarkColors
            Inherits ProfessionalColorTable
            Public Overrides ReadOnly Property ToolStripDropDownBackground As Color
                Get
                    Return Theme.Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property MenuBorder As Color
                Get
                    Return Theme.Border
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemBorder As Color
                Get
                    Return Theme.Surface3
                End Get
            End Property
            Public Overrides ReadOnly Property MenuItemSelected As Color
                Get
                    Return Theme.Surface3
                End Get
            End Property
            Public Overrides ReadOnly Property ImageMarginGradientBegin As Color
                Get
                    Return Theme.Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ImageMarginGradientMiddle As Color
                Get
                    Return Theme.Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property ImageMarginGradientEnd As Color
                Get
                    Return Theme.Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property SeparatorDark As Color
                Get
                    Return Theme.Border
                End Get
            End Property
            Public Overrides ReadOnly Property SeparatorLight As Color
                Get
                    Return Theme.Border
                End Get
            End Property
            Public Overrides ReadOnly Property CheckBackground As Color
                Get
                    Return Theme.Surface2
                End Get
            End Property
            Public Overrides ReadOnly Property CheckSelectedBackground As Color
                Get
                    Return Theme.Surface3
                End Get
            End Property
            Public Overrides ReadOnly Property CheckPressedBackground As Color
                Get
                    Return Theme.Surface3
                End Get
            End Property
        End Class
    End Class

End Namespace

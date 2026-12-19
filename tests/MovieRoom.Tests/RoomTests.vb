Imports System.IO
Imports System.Linq
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Threading.Tasks
Imports MovieRoom
Imports Xunit

''' <summary>A real host and guest talking over localhost (no router, STUN or signalling).</summary>
Public Class RoomTests

    Private Shared Async Function WaitUntil(cond As Func(Of Boolean), Optional seconds As Integer = 10) As Task
        Dim until As DateTime = DateTime.UtcNow.AddSeconds(seconds)
        While Not cond()
            If DateTime.UtcNow > until Then Throw New TimeoutException("Condition not met in time")
            Await Task.Delay(20)
        End While
    End Function

    Private Shared Async Function StartHostAsync(Optional password As String = "", Optional mode As RoomMode = RoomMode.Stream) As Task(Of HostRoom)
        Dim host As New HostRoom("Host", New HostOptions With {.LocalOnly = True, .Port = 0, .Password = password, .Mode = mode})
        Await host.StartAsync()
        Return host
    End Function

    Private Shared Function Join(host As HostRoom, name As String, Optional password As String = "") As Task(Of GuestRoom)
        Return GuestRoom.JoinAsync(name, New JoinOptions With {.CodeOrInvite = host.InviteText(), .Password = password}, Nothing, CancellationToken.None)
    End Function

    <Fact>
    Public Async Function GuestJoinsChatsAndControlsPlayback() As Task
        Using host As HostRoom = Await StartHostAsync("secret")
            Dim chats As New Concurrent.ConcurrentQueue(Of String)
            AddHandler host.ChatReceived, Sub(n, t, isMe) chats.Enqueue(n & ":" & t)
            Using guest As GuestRoom = Await Join(host, "Maria", "secret")
                Assert.Equal(1, guest.MyId)
                Await WaitUntil(Function() host.State().Members.Count = 2)
                Assert.Equal("Maria", host.State().Members(1).Name)
                Await WaitUntil(Function() guest.ClockReady)

                guest.SendChat("hello there")
                Await WaitUntil(Function() chats.Contains("Maria:hello there"))

                ' a playlist item, then the guest presses play
                Dim tmp As String = Path.GetTempFileName()
                File.WriteAllBytes(tmp, RandomNumberGenerator.GetBytes(300000))
                Try
                    host.AddFiles({tmp})
                    Await WaitUntil(Function() guest.State().Playlist.Count = 1 AndAlso guest.CurrentPlayback().ItemId >= 0)
                    Assert.False(guest.CurrentPlayback().Playing)
                    guest.Command("play")
                    Await WaitUntil(Function() host.CurrentPlayback().Playing AndAlso guest.CurrentPlayback().Playing)
                    Await Task.Delay(300)
                    ' both see (about) the same position
                    Assert.InRange(Math.Abs(host.ExpectedPosition() - guest.ExpectedPosition()), 0.0, 0.15)
                    guest.Command("seek", 120)
                    Await WaitUntil(Function() guest.ExpectedPosition() > 119)
                    host.Command("pause")
                    Await WaitUntil(Function() Not guest.CurrentPlayback().Playing)

                    ' host-only controls: the guest's command is refused
                    Dim refused As Boolean = False
                    AddHandler guest.ActivityReceived, Sub(t) If t.Contains("Only the host") Then refused = True
                    host.SetHostOnly(True)
                    Await WaitUntil(Function() guest.State().HostOnly)
                    guest.Command("play")
                    Await WaitUntil(Function() refused)
                    Assert.False(host.CurrentPlayback().Playing)
                Finally
                    File.Delete(tmp)
                End Try
            End Using
            Await WaitUntil(Function() host.State().Members.Count = 1)
        End Using
    End Function

    <Fact>
    Public Async Function WrongPasswordIsRejected() As Task
        Using host As HostRoom = Await StartHostAsync("right")
            Dim ex = Await Assert.ThrowsAsync(Of JoinException)(Function() Join(host, "Eve", "wrong"))
            Assert.Contains("password", ex.Message)
            Assert.Single(host.State().Members)
        End Using
    End Function

    <Fact>
    Public Async Function StreamModeSendsTheFileWithRanges() As Task
        Dim tmp As String = Path.GetTempFileName()
        Dim data As Byte() = RandomNumberGenerator.GetBytes(5 * 1024 * 1024 + 12345)
        File.WriteAllBytes(tmp, data)
        Try
            Using host As HostRoom = Await StartHostAsync()
                host.AddFiles({tmp})
                Using guest As GuestRoom = Await Join(host, "Kostas")
                    Await WaitUntil(Function() guest.State().Playlist.Count = 1)
                    Dim item As PlaylistItem = guest.State().Playlist(0)
                    Dim url As String = guest.StreamUrl(item)
                    Using http As New HttpClient()
                        ' whole file
                        Dim all As Byte() = Await http.GetByteArrayAsync(url)
                        Assert.Equal(data.Length, all.Length)
                        Assert.True(all.SequenceEqual(data))
                        ' a range in the middle (what the player asks for after a seek)
                        Using req As New HttpRequestMessage(HttpMethod.Get, url)
                            req.Headers.Range = New Headers.RangeHeaderValue(3000000, 4999999)
                            Using resp = Await http.SendAsync(req)
                                Assert.Equal(Net.HttpStatusCode.PartialContent, resp.StatusCode)
                                Dim part As Byte() = Await resp.Content.ReadAsByteArrayAsync()
                                Assert.Equal(2000000, part.Length)
                                Assert.True(part.SequenceEqual(data.Skip(3000000).Take(2000000)))
                            End Using
                        End Using
                        ' wrong token: nothing
                        Dim bad As String = url.Replace("/" & item.Id & "/", "/999/")
                        Using resp = Await http.GetAsync(bad)
                            Assert.Equal(Net.HttpStatusCode.NotFound, resp.StatusCode)
                        End Using
                    End Using
                    ' a player that stops reading early (seek) must not break the next request
                    Using http As New HttpClient()
                        Using resp = Await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead)
                            Using s = Await resp.Content.ReadAsStreamAsync()
                                Dim buf(100000) As Byte
                                Await s.ReadAsync(buf)
                            End Using
                        End Using
                        Dim again As Byte() = Await http.GetByteArrayAsync(url)
                        Assert.True(again.SequenceEqual(data))
                    End Using
                End Using
            End Using
        Finally
            File.Delete(tmp)
        End Try
    End Function

    <Fact>
    Public Async Function AutoPauseWaitsForBufferingGuestAndSubtitlesReachEveryone() As Task
        Dim tmp As String = Path.GetTempFileName()
        File.WriteAllBytes(tmp, New Byte(1000) {})
        Dim srt As String = Path.Combine(Path.GetTempPath(), "mr-test-" & Guid.NewGuid().ToString("N") & ".srt")
        File.WriteAllText(srt, "1" & vbCrLf & "00:00:01,000 --> 00:00:02,000" & vbCrLf & "Γεια σου" & vbCrLf)
        Try
            Using host As HostRoom = Await StartHostAsync()
                host.AddFiles({tmp})
                Using guest As GuestRoom = Await Join(host, "Eleni")
                    host.Command("play")
                    Await WaitUntil(Function() guest.CurrentPlayback().Playing)
                    guest.ReportBuffering(True)
                    Await WaitUntil(Function() Not host.CurrentPlayback().Playing AndAlso host.CurrentPlayback().Reason = "buffering")
                    guest.ReportBuffering(False)
                    Await WaitUntil(Function() host.CurrentPlayback().Playing)

                    host.SetSubtitleFile(srt)
                    Await WaitUntil(Function() guest.Subtitles().Kind = "file")
                    Assert.Contains("Γεια σου", guest.Subtitles().Content)

                    ' ready check: starts by itself once everyone is ready
                    host.StartReadyCheck()
                    Await WaitUntil(Function() guest.State().ReadyCheck AndAlso Not guest.CurrentPlayback().Playing)
                    host.SetReady(True)
                    guest.SetReady(True)
                    Await WaitUntil(Function() guest.CurrentPlayback().Playing, 10)
                End Using
            End Using
        Finally
            File.Delete(tmp)
            File.Delete(srt)
        End Try
    End Function

    <Fact>
    Public Async Function GuestIsToldWhenHostCloses() As Task
        Dim host As HostRoom = Await StartHostAsync()
        Using guest As GuestRoom = Await Join(host, "Giorgos")
            Dim reason As String = Nothing
            AddHandler guest.Disconnected, Sub(r) reason = r
            host.Close()
            Await WaitUntil(Function() reason IsNot Nothing)
            Assert.Contains("closed", reason)
        End Using
    End Function
End Class

Public Class RoomRuleTests
    <Fact>
    Public Async Function PlayDuringReadyCheckEndsItForEveryone() As Task
        Dim tmp As String = IO.Path.GetTempFileName()
        Try
            Using host As New HostRoom("Host", New HostOptions With {.LocalOnly = True, .Port = 0})
                Await host.StartAsync()
                host.AddFiles({tmp})
                Using guest As GuestRoom = Await GuestRoom.JoinAsync("Ana", New JoinOptions With {.CodeOrInvite = host.InviteText()}, Nothing, Threading.CancellationToken.None)
                    host.StartReadyCheck()
                    Dim until As DateTime = DateTime.UtcNow.AddSeconds(5)
                    While Not guest.State().ReadyCheck AndAlso DateTime.UtcNow < until
                        Await Task.Delay(20)
                    End While
                    Assert.True(guest.State().ReadyCheck)
                    host.Command("play")
                    until = DateTime.UtcNow.AddSeconds(5)
                    While guest.State().ReadyCheck AndAlso DateTime.UtcNow < until
                        Await Task.Delay(20)
                    End While
                    Assert.False(guest.State().ReadyCheck)
                    Assert.True(guest.CurrentPlayback().Playing)
                End Using
            End Using
        Finally
            IO.File.Delete(tmp)
        End Try
    End Function

    <Fact>
    Public Async Function KickedGuestIsToldWhy() As Task
        Using host As New HostRoom("Host", New HostOptions With {.LocalOnly = True, .Port = 0})
            Await host.StartAsync()
            Using guest As GuestRoom = Await GuestRoom.JoinAsync("Bob", New JoinOptions With {.CodeOrInvite = host.InviteText()}, Nothing, Threading.CancellationToken.None)
                Dim reason As String = Nothing
                AddHandler guest.Disconnected, Sub(r) reason = r
                host.Kick(guest.MyId)
                Dim until As DateTime = DateTime.UtcNow.AddSeconds(5)
                While reason Is Nothing AndAlso DateTime.UtcNow < until
                    Await Task.Delay(20)
                End While
                Assert.Contains("removed", reason)
            End Using
        End Using
    End Function
End Class

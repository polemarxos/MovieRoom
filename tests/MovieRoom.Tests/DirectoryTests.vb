Imports System.Net
Imports System.Net.Sockets
Imports System.Text
Imports System.Text.Json.Nodes
Imports System.Threading.Tasks
Imports MovieRoom
Imports Xunit

Public Class DirectoryTests

    Private Shared Function NtfyLine(info As RoomInfo, Optional ts As Long = 0) As String
        Dim o As JsonObject = info.ToJson()
        If ts <> 0 Then o("ts") = ts
        Dim ev As New JsonObject()
        ev("event") = "message" : ev("message") = o.ToJsonString()
        Return ev.ToJsonString()
    End Function

    <Fact>
    Public Sub PublicListKeepsTheNewestAndDropsClosedAndOld()
        Dim now As Long = Signaling.NowSeconds()
        Dim a As New RoomInfo With {.Code = "K7PQ-2XMD", .Name = "Movie night", .HostName = "Nikos", .People = 2, .Candidates = New Collections.Generic.List(Of String) From {"192.168.1.5:47800"}}
        Dim aLater As New RoomInfo With {.Code = "K7PQ-2XMD", .Name = "Movie night", .HostName = "Nikos", .People = 4}
        Dim b As New RoomInfo With {.Code = "AAAA-CCCC", .Name = "Closed", .Closed = True}
        Dim c As New RoomInfo With {.Code = "DDDD-EEEE", .Name = "Old"}
        Dim lines As String = String.Join(vbLf, {NtfyLine(a, now - 30), NtfyLine(aLater, now - 5), NtfyLine(b), NtfyLine(c, now - 1000), "{""event"":""keepalive""}", "not json"})
        Dim list = RoomDirectory.ParsePublic(lines)
        Assert.Single(list)
        Assert.Equal("K7PQ-2XMD", list(0).Code)
        Assert.Equal(4, list(0).People)
        Assert.Empty(list(0).Candidates)          ' public entries never carry addresses
        Assert.Equal(RoomSource.PublicList, list(0).Source)
    End Sub

    <Fact>
    Public Sub BadAnnouncementsAreIgnored()
        Assert.Null(RoomInfo.FromJson(JsonNode.Parse("{""mr"":1,""code"":""nonsense""}").AsObject(), RoomSource.Lan))
        Assert.Null(RoomInfo.FromJson(JsonNode.Parse("{""code"":""K7PQ-2XMD""}").AsObject(), RoomSource.Lan))
        Dim long1 As New RoomInfo With {.Code = "K7PQ-2XMD", .Name = New String("x"c, 500)}
        Assert.Equal(40, RoomInfo.FromJson(long1.ToJson(), RoomSource.Lan).Name.Length)
    End Sub

    <Fact>
    Public Sub LanRoomJoinsWithAnInvite()
        Dim r As New RoomInfo With {.Code = "K7PQ-2XMD", .Candidates = New Collections.Generic.List(Of String) From {"192.168.1.5:47800"}}
        Dim code As String = Nothing
        Dim cands As Collections.Generic.List(Of String) = Nothing
        Assert.True(RoomCode.ParseJoinText(r.JoinText(), code, cands))
        Assert.Equal("192.168.1.5:47800", cands(0))
        Assert.Equal("K7PQ-2XMD", New RoomInfo With {.Code = "K7PQ-2XMD"}.JoinText())
    End Sub

    <Fact>
    Public Async Function LanBrowserHearsAnnouncements() As Task
        Dim port As Integer
        Using probe As New UdpClient(New IPEndPoint(IPAddress.Loopback, 0))
            port = CType(probe.Client.LocalEndPoint, IPEndPoint).Port
        End Using
        Using browser As New LanBrowser()
            Dim seen As New TaskCompletionSource(Of RoomInfo)
            AddHandler browser.RoomSeen, Sub(i) seen.TrySetResult(i)
            Assert.True(browser.Start(port))
            Dim info As New RoomInfo With {.Code = "K7PQ-2XMD", .Name = "Living room", .HostName = "Eleni", .Title = "Big Movie", .People = 3, .Locked = True,
                                           .Candidates = New Collections.Generic.List(Of String) From {"10.9.9.9:47800"}}
            Using sender As New UdpClient()
                Dim data As Byte() = Encoding.UTF8.GetBytes(info.ToJson().ToJsonString())
                For i As Integer = 1 To 3
                    Await sender.SendAsync(data, New IPEndPoint(IPAddress.Loopback, port))
                    Await Task.Delay(50)
                Next
            End Using
            Dim got As RoomInfo = Await seen.Task.WaitAsync(TimeSpan.FromSeconds(5))
            Assert.Equal("Living room", got.Name)
            Assert.True(got.Locked)
            Assert.Equal(RoomSource.Lan, got.Source)
            ' the address it came from goes first
            Assert.Equal("127.0.0.1:47800", got.Candidates(0))
        End Using
    End Function

    <Fact>
    Public Async Function HostInfoDescribesTheRoom() As Task
        Dim tmp As String = IO.Path.Combine(IO.Path.GetTempPath(), "Big Movie " & Guid.NewGuid().ToString("N").Substring(0, 6) & ".mkv")
        IO.File.WriteAllBytes(tmp, New Byte(100) {})
        Try
            Using host As New HostRoom("Maria", New HostOptions With {.LocalOnly = True, .Port = 0, .Password = "x", .RoomName = ""})
                Await host.StartAsync()
                host.AddFiles({tmp})
                Dim i As RoomInfo = host.Info()
                Assert.Equal("Maria's room", i.Name)
                Assert.StartsWith("Big Movie", i.Title)
                Assert.True(i.Locked)
                Assert.Equal(1, i.People)
                Assert.Contains("127.0.0.1:", i.Candidates(0))
            End Using
        Finally
            IO.File.Delete(tmp)
        End Try
    End Function
End Class

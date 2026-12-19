Imports System.Collections.Generic
Imports System.Net
Imports System.Text
Imports System.Text.Json.Nodes
Imports MovieRoom
Imports Xunit

Public Class RoomCodeTests
    <Fact>
    Public Sub NewCodesAreValidAndDifferent()
        Dim a As String = RoomCode.NewCode(), b As String = RoomCode.NewCode()
        Assert.True(RoomCode.IsValid(a))
        Assert.Equal(9, a.Length)
        Assert.Equal("-"c, a(4))
        Assert.NotEqual(a, b)
    End Sub

    <Fact>
    Public Sub NormalizeAcceptsSpacesLowerCaseAndNoDash()
        Assert.Equal("K7PQ-2XMD", RoomCode.Normalize(" k7pq 2xmd "))
        Assert.True(RoomCode.IsValid("k7pq2xmd"))
        Assert.False(RoomCode.IsValid("K7PQ-2XM"))
        Assert.False(RoomCode.IsValid("K0PQ-2XMD"))   ' 0 is not in the alphabet
    End Sub

    <Fact>
    Public Sub SealOpensOnlyWithTheSameCode()
        Dim k1 As Byte() = RoomCode.SignalKey("K7PQ-2XMD")
        Dim k2 As Byte() = RoomCode.SignalKey("K7PQ-2XME")
        Dim s As String = RoomCode.Seal(k1, "hello")
        Assert.Equal("hello", RoomCode.Open(k1, s))
        Assert.Null(RoomCode.Open(k2, s))
        Assert.Null(RoomCode.Open(k1, "not base64!"))
    End Sub

    <Fact>
    Public Sub TopicDependsOnCodeOnly()
        Assert.Equal(RoomCode.Topic("k7pq2xmd"), RoomCode.Topic("K7PQ-2XMD"))
        Assert.NotEqual(RoomCode.Topic("K7PQ-2XMD"), RoomCode.Topic("K7PQ-2XME"))
        Assert.StartsWith("movieroom-", RoomCode.Topic("K7PQ-2XMD"))
    End Sub

    <Fact>
    Public Sub RoomKeyDependsOnPassword()
        Assert.NotEqual(Convert.ToBase64String(RoomCode.RoomKey("K7PQ-2XMD", "")), Convert.ToBase64String(RoomCode.RoomKey("K7PQ-2XMD", "x")))
        Assert.Equal(Convert.ToBase64String(RoomCode.RoomKey("k7pq2xmd", "pw")), Convert.ToBase64String(RoomCode.RoomKey("K7PQ-2XMD", "pw")))
    End Sub

    <Fact>
    Public Sub InviteRoundTrip()
        Dim inv As String = RoomCode.MakeInvite("K7PQ-2XMD", {"192.168.1.5:47800", "[2a02::1]:47800"})
        Dim code As String = Nothing
        Dim cands As List(Of String) = Nothing
        Assert.True(RoomCode.ParseJoinText("Join me! " & inv & " see you", code, cands))
        Assert.Equal("K7PQ-2XMD", code)
        Assert.Equal(2, cands.Count)
        Assert.Equal("[2a02::1]:47800", cands(1))
        Assert.True(RoomCode.ParseJoinText("k7pq-2xmd", code, cands))
        Assert.Empty(cands)
        Assert.False(RoomCode.ParseJoinText("hello", code, cands))
        Assert.False(RoomCode.ParseJoinText("MR1.garbage!!", code, cands))
    End Sub
End Class

Public Class SyncTests
    <Fact>
    Public Sub SmallDriftIsIgnored()
        Dim d = SyncMath.Decide(100.0, 100.05, True)
        Assert.False(d.Seek)
        Assert.Equal(1.0, d.Speed)
    End Sub

    <Fact>
    Public Sub BehindPlaysFasterAheadSlower()
        Assert.True(SyncMath.Decide(100.0, 99.5, True).Speed > 1.0)
        Assert.True(SyncMath.Decide(100.0, 100.5, True).Speed < 1.0)
        Assert.True(SyncMath.Decide(100.0, 99.0, True).Speed <= 1.0 + SyncMath.MaxNudge)
    End Sub

    <Fact>
    Public Sub FarOffSeeks()
        Dim d = SyncMath.Decide(100.0, 90.0, True)
        Assert.True(d.Seek)
        Assert.InRange(d.SeekTo, 100.0, 100.5)
        Dim p = SyncMath.Decide(50.0, 52.0, False)
        Assert.True(p.Seek)
        Assert.Equal(50.0, p.SeekTo)
        Assert.False(SyncMath.Decide(50.0, 50.1, False).Seek)
    End Sub

    <Fact>
    Public Sub PlaybackPositionMovesOnlyWhilePlaying()
        Dim pb As New Playback With {.Playing = True, .Position = 10, .HostMs = 1000}
        Assert.Equal(12.5, pb.PositionAt(3500), 3)
        pb.Playing = False
        Assert.Equal(10.0, pb.PositionAt(3500), 3)
    End Sub

    <Fact>
    Public Sub FormatTime()
        Assert.Equal("0:05", SyncMath.FormatTime(5.9))
        Assert.Equal("4:05", SyncMath.FormatTime(245))
        Assert.Equal("1:02:14", SyncMath.FormatTime(3734))
        Assert.Equal("0:00", SyncMath.FormatTime(Double.NaN))
    End Sub

    <Fact>
    Public Sub ClockSyncUsesFastestSample()
        Dim c As New ClockSync()
        c.AddSample(1000, 6000, 1400)   ' rtt 400 -> offset 4800
        c.AddSample(2000, 7020, 2040)   ' rtt 40  -> offset 5000
        Assert.Equal(5000L, c.OffsetMs)
        Assert.Equal(40L, c.RttMs)
    End Sub
End Class

Public Class ModelTests
    <Fact>
    Public Sub RoomStateRoundTrip()
        Dim r As New RoomState With {.Mode = RoomMode.Sync, .HostOnly = True, .AutoPause = False, .ReadyCheck = True}
        r.Members.Add(New Member With {.Id = 3, .Name = "Νίκος", .Ready = True, .HasFile = False})
        r.Playlist.Add(New PlaylistItem With {.Id = 7, .Title = "Movie.mkv", .Size = 123456789012L, .Fingerprint = "abc", .Duration = 6000.5, .LocalPath = "C:\secret\Movie.mkv"})
        Dim json As String = r.ToJson().ToJsonString()
        Assert.DoesNotContain("secret", json)        ' the host's path is never sent
        Dim b As RoomState = RoomState.FromJson(DirectCast(JsonNode.Parse(json), JsonObject))
        Assert.Equal(RoomMode.Sync, b.Mode)
        Assert.True(b.HostOnly) : Assert.False(b.AutoPause) : Assert.True(b.ReadyCheck)
        Assert.Equal("Νίκος", b.Members(0).Name)
        Assert.False(b.Members(0).HasFile)
        Assert.Equal(123456789012L, b.Playlist(0).Size)
        Assert.Equal(".mkv", b.Playlist(0).Extension())
    End Sub

    <Fact>
    Public Sub SubtitleDecoding()
        Dim greek As String = "Καλησπέρα"
        Assert.Equal(greek, FileTools.DecodeSubtitle(Encoding.UTF8.GetBytes(greek)))
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
        Assert.Equal(greek, FileTools.DecodeSubtitle(Encoding.GetEncoding(1253).GetBytes(greek), 1253))
        Dim bom As Byte() = {&HEF, &HBB, &HBF}
        Dim withBom As Byte() = bom.Concat(Encoding.UTF8.GetBytes("Hi")).ToArray()
        Assert.Equal("Hi", FileTools.DecodeSubtitle(withBom))
    End Sub

    <Fact>
    Public Sub FingerprintDiffersWhenContentDiffers()
        Dim a(3 * 1024 * 1024) As Byte
        Dim b(3 * 1024 * 1024) As Byte
        b(b.Length \ 2) = 1
        Using sa As New IO.MemoryStream(a), sb As New IO.MemoryStream(b), sa2 As New IO.MemoryStream(a)
            Assert.NotEqual(FileTools.Fingerprint(sa), FileTools.Fingerprint(sb))
            sa.Position = 0
            Assert.Equal(FileTools.Fingerprint(sa), FileTools.Fingerprint(sa2))
        End Using
    End Sub

    <Fact>
    Public Sub SafeFileName()
        Assert.Equal("a_b_c.srt", FileTools.SafeFileName("a/b:c.srt"))
        Assert.Equal("file", FileTools.SafeFileName("  "))
    End Sub
End Class

Public Class NetTests
    <Fact>
    Public Sub StunResponseIsParsed()
        Dim tx As Byte() = Enumerable.Range(1, 12).Select(Function(i) CByte(i)).ToArray()
        ' binding success with XOR-MAPPED-ADDRESS for 203.0.113.9:47800
        Dim resp As New List(Of Byte) From {&H1, &H1, 0, 12, &H21, &H12, &HA4, &H42}
        resp.AddRange(tx)
        Dim port As Integer = 47800 Xor &H2112
        Dim ip As Byte() = {203, 0, 113, 9}
        Dim cookie As Byte() = {&H21, &H12, &HA4, &H42}
        resp.AddRange({CByte(0), CByte(&H20), CByte(0), CByte(8), CByte(0), CByte(1), CByte(port >> 8), CByte(port And &HFF)})
        For i As Integer = 0 To 3
            resp.Add(ip(i) Xor cookie(i))
        Next
        Dim ep As IPEndPoint = NetUtil.ParseStunResponse(resp.ToArray(), tx)
        Assert.NotNull(ep)
        Assert.Equal("203.0.113.9:47800", ep.ToString())
        Dim wrongTx As Byte() = New Byte(11) {}
        Assert.Null(NetUtil.ParseStunResponse(resp.ToArray(), wrongTx))
    End Sub

    <Fact>
    Public Sub EndpointFormatting()
        Dim ep As IPEndPoint = Nothing
        Assert.True(NetUtil.TryParseEndpoint("[2a02:587::1]:47800", ep))
        Assert.Equal("[2a02:587::1]:47800", NetUtil.FormatEndpoint(ep))
        Assert.True(NetUtil.TryParseEndpoint("10.0.0.2:5", ep))
        Assert.False(NetUtil.TryParseEndpoint("nonsense", ep))
        Assert.True(NetUtil.IsPrivateV4(IPAddress.Parse("100.72.1.1")))     ' CGNAT
        Assert.False(NetUtil.IsPrivateV4(IPAddress.Parse("85.1.2.3")))
        Assert.True(NetUtil.IsGlobalV6(IPAddress.Parse("2a02:587::1")))
        Assert.False(NetUtil.IsGlobalV6(IPAddress.Parse("fe80::1")))
    End Sub

    <Fact>
    Public Sub UpnpDescriptionIsParsed()
        Dim xml As String = "<?xml version=""1.0""?><root xmlns=""urn:schemas-upnp-org:device-1-0""><device><deviceList><device><deviceList><device>" &
            "<serviceList><service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType>" &
            "<controlURL>/ctl/IPConn</controlURL></service></serviceList></device></deviceList></device></deviceList></device></root>"
        Dim r = UpnpPortMapper.FindControlUrl(xml, "http://192.168.1.1:5000/rootDesc.xml")
        Assert.Equal("http://192.168.1.1:5000/ctl/IPConn", r.ControlUrl)
        Assert.Equal("urn:schemas-upnp-org:service:WANIPConnection:1", r.ServiceType)
        Assert.Equal("http://192.168.1.1:5000/rootDesc.xml", UpnpPortMapper.HeaderValue("HTTP/1.1 200 OK" & vbCrLf & "Location: http://192.168.1.1:5000/rootDesc.xml" & vbCrLf, "LOCATION"))
    End Sub

    <Fact>
    Public Sub RangeHeaders()
        Dim a As Long, b As Long
        Assert.True(StreamProxy.ParseRange("bytes=0-", 1000, a, b)) : Assert.Equal(0L, a) : Assert.Equal(999L, b)
        Assert.True(StreamProxy.ParseRange("bytes=100-199", 1000, a, b)) : Assert.Equal(100L, a) : Assert.Equal(199L, b)
        Assert.True(StreamProxy.ParseRange("bytes=-100", 1000, a, b)) : Assert.Equal(900L, a) : Assert.Equal(999L, b)
        Assert.True(StreamProxy.ParseRange("bytes=900-5000", 1000, a, b)) : Assert.Equal(999L, b)
        Assert.False(StreamProxy.ParseRange("bytes=1000-", 1000, a, b))
        Assert.True(StreamProxy.ParseRange(Nothing, 1000, a, b))
    End Sub

    <Fact>
    Public Sub UpdaterChecksums()
        Dim sums As String = "aa" & New String("b"c, 62) & "  MovieRoom-win-x64.zip" & vbLf & "cc" & New String("d"c, 62) & " *MovieRoom.exe"
        Assert.Equal("aa" & New String("b"c, 62), Updater.HashFromSums(sums, "movieroom-win-x64.zip"))
        Assert.Equal("cc" & New String("d"c, 62), Updater.HashFromSums(sums, "MovieRoom.exe"))
        Assert.Equal("", Updater.HashFromSums(sums, "other.zip"))
        Assert.True(Updater.IsGithubUrl("https://github.com/polemarxos/MovieRoom/releases/download/1.0.0/MovieRoom-win-x64.zip"))
        Assert.False(Updater.IsGithubUrl("http://github.com/x"))
        Assert.False(Updater.IsGithubUrl("https://evil.example/x"))
    End Sub

    <Fact>
    Public Sub MpvAssetNames()
        Assert.Matches(ToolsManager.MpvAssetPattern, "mpv-x86_64-20260822-git-49418246f3.7z")
        Assert.DoesNotMatch(ToolsManager.MpvAssetPattern, "mpv-x86_64-v3-20260822-git-49418246f3.7z")
        Assert.DoesNotMatch(ToolsManager.MpvAssetPattern, "mpv-dev-x86_64-20260822-git-49418246f3.7z")
        Assert.False(ToolsManager.IsAllowedUrl("https://example.com/mpv.7z"))
    End Sub
End Class

Public Class SignalingTests
    <Fact>
    Public Sub NtfyLinesAreDecryptedOnlyForThisRoom()
        Dim sig As New Signaling("https://ntfy.sh", "K7PQ-2XMD")
        Dim payload As New JsonObject()
        payload("k") = "offer" : payload("ts") = Signaling.NowSeconds()
        Dim sealedText As String = RoomCode.Seal(RoomCode.SignalKey("K7PQ-2XMD"), payload.ToJsonString())
        Dim line As New JsonObject()
        line("id") = "abc" : line("event") = "message" : line("message") = sealedText
        Dim m As JsonObject = sig.ParseLine(line.ToJsonString())
        Assert.NotNull(m)
        Assert.Equal("offer", Json.Str(m, "k"))
        ' another room's message, keepalives and old messages are ignored
        Dim other As String = RoomCode.Seal(RoomCode.SignalKey("AAAA-AAAA"), payload.ToJsonString())
        line("message") = other
        Assert.Null(sig.ParseLine(line.ToJsonString()))
        Assert.Null(sig.ParseLine("{""event"":""keepalive""}"))
        payload("ts") = Signaling.NowSeconds() - 3600
        line("message") = RoomCode.Seal(RoomCode.SignalKey("K7PQ-2XMD"), payload.ToJsonString())
        Assert.Null(sig.ParseLine(line.ToJsonString()))
    End Sub

    <Fact>
    Public Sub JsonHelpersReadInMemoryAndParsedValues()
        Dim o As New JsonObject()
        o("i") = 5 : o("l") = 123456789012L : o("d") = 1.5 : o("b") = True : o("s") = "x"
        Assert.Equal(5L, Json.Int(o, "i")) : Assert.Equal(123456789012L, Json.Int(o, "l"))
        Assert.Equal(1.5, Json.Num(o, "d")) : Assert.True(Json.Bool(o, "b")) : Assert.Equal("x", Json.Str(o, "s"))
        Dim p As JsonObject = DirectCast(JsonNode.Parse(o.ToJsonString()), JsonObject)
        Assert.Equal(5L, Json.Int(p, "i")) : Assert.Equal(1.5, Json.Num(p, "d")) : Assert.True(Json.Bool(p, "b"))
        Assert.Equal(7L, Json.Int(p, "missing", 7))
        Assert.Equal(2L, Json.Int(p, "d"))      ' 1.5 rounds to 2
    End Sub
End Class

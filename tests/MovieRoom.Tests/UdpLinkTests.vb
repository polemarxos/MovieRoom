Imports System.IO
Imports System.Linq
Imports System.Net
Imports System.Net.Sockets
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Threading.Tasks
Imports MovieRoom
Imports Xunit

Public Class UdpLinkTests

    Private Shared Function Bound() As UdpClient
        Dim u As UdpClient = NetUtil.NewUdp()
        Return u
    End Function

    Private Shared Function Loop4(u As UdpClient) As IPEndPoint
        Return New IPEndPoint(IPAddress.Loopback, CType(u.Client.LocalEndPoint, IPEndPoint).Port)
    End Function

    <Fact>
    Public Async Function PunchFindsTheOtherSideAndCarriesALargeStream() As Task
        Dim a As UdpClient = Bound(), b As UdpClient = Bound()
        Dim aEp As IPEndPoint = Loop4(a), bEp As IPEndPoint = Loop4(b)
        ' the guest learns the host's address a little later (as with signalling)
        Dim hostKnown As Boolean = False
        Dim pa As Task(Of IPEndPoint) = UdpLink.PunchAsync(a, Function() New Collections.Generic.List(Of IPEndPoint) From {bEp}, "join42", "H"c, 10000, CancellationToken.None)
        Dim pb As Task(Of IPEndPoint) = UdpLink.PunchAsync(b, Function() If(hostKnown, New Collections.Generic.List(Of IPEndPoint) From {aEp}, New Collections.Generic.List(Of IPEndPoint)), "join42", "G"c, 10000, CancellationToken.None)
        Await Task.Delay(400)
        hostKnown = True
        Dim ra As IPEndPoint = Await pa, rb As IPEndPoint = Await pb
        Assert.Equal(bEp.Port, ra.Port)
        Assert.Equal(aEp.Port, rb.Port)

        Dim key As Byte() = RoomCode.RoomKey("K7PQ-2XMD", "")
        Using sa As Stream = UdpLink.OpenStream(a, ra, "join42"), sb As Stream = UdpLink.OpenStream(b, rb, "join42")
            Dim hs As Task(Of PeerConnection) = SecureChannel.HandshakeAsync(sa, PeerRole.Host, key, CancellationToken.None)
            Dim guest As PeerConnection = Await SecureChannel.HandshakeAsync(sb, PeerRole.Guest, key, CancellationToken.None)
            Dim host As PeerConnection = Await hs
            Dim data As Byte() = RandomNumberGenerator.GetBytes(5 * 1024 * 1024)
            Dim received As New MemoryStream()
            Dim done As New TaskCompletionSource(Of Boolean)
            AddHandler guest.BinaryReceived, Sub(p, kind, chunk)
                                                 SyncLock received
                                                     received.Write(chunk)
                                                     If received.Length >= data.Length Then done.TrySetResult(True)
                                                 End SyncLock
                                             End Sub
            host.Start() : guest.Start()
            For off As Integer = 0 To data.Length - 1 Step 65536
                Await host.SendDataAsync(data.Skip(off).Take(Math.Min(65536, data.Length - off)).ToArray(), CancellationToken.None)
            Next
            Assert.True(Await done.Task.WaitAsync(TimeSpan.FromSeconds(60)))
            Assert.True(received.ToArray().SequenceEqual(data))
            host.Close("done") : guest.Close("done")
        End Using
    End Function

    <Fact>
    Public Async Function NoAnswerGivesNothing() As Task
        Using a As UdpClient = Bound(), silent As UdpClient = Bound()
            Dim r As IPEndPoint = Await UdpLink.PunchAsync(a, Function() New Collections.Generic.List(Of IPEndPoint) From {Loop4(silent)}, "j", "G"c, 800, CancellationToken.None)
            Assert.Null(r)
        End Using
    End Function

    <Fact>
    Public Sub PunchPacketsOnlyMatchTheirJoin()
        Dim p As Byte() = UdpLink.PunchPacket("abc", "H"c)
        Assert.True(UdpLink.IsPeerPunch(p, p.Length, "abc", "H"c))
        Assert.False(UdpLink.IsPeerPunch(p, p.Length, "abd", "H"c))
        Assert.False(UdpLink.IsPeerPunch(p, p.Length, "abc", "G"c))
        Assert.Equal(UdpLink.ConversationId("x1"), UdpLink.ConversationId("x1"))
    End Sub
End Class

Public Class UpnpTests
    <Fact>
    Public Sub EveryInternetConnectionOfTheRouterIsFound()
        ' a typical DSL router: an unused IP connection listed before the PPPoE one that is really used
        Dim xml As String = "<?xml version=""1.0""?><root xmlns=""urn:schemas-upnp-org:device-1-0""><device><deviceList><device><deviceList>" &
            "<device><serviceList><service><serviceType>urn:schemas-upnp-org:service:WANIPConnection:1</serviceType><controlURL>/upnp/control/WANIPConn1</controlURL></service></serviceList></device>" &
            "<device><serviceList><service><serviceType>urn:schemas-upnp-org:service:WANPPPConnection:1</serviceType><controlURL>/upnp/control/WANPPPConn1</controlURL></service>" &
            "<service><serviceType>urn:schemas-upnp-org:service:Layer3Forwarding:1</serviceType><controlURL>/l3f</controlURL></service></serviceList></device>" &
            "</deviceList></device></deviceList></device></root>"
        Dim list = UpnpPortMapper.FindServices(xml, "http://192.168.1.1:49652/desc.xml")
        Assert.Equal(2, list.Count)
        Assert.Equal("http://192.168.1.1:49652/upnp/control/WANIPConn1", list(0).ControlUrl)
        Assert.Equal("urn:schemas-upnp-org:service:WANPPPConnection:1", list(1).ServiceType)
    End Sub
End Class

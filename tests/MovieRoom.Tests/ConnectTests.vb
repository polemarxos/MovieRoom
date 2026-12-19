Imports System.IO
Imports System.Net
Imports System.Net.Sockets
Imports System.Text.Json.Nodes
Imports System.Threading
Imports System.Threading.Tasks
Imports MovieRoom
Imports Xunit

''' <summary>The extra ways of connecting that are used when a plain connection is blocked.</summary>
Public Class ConnectTests

    Private Shared Function FreeUdpPort() As Integer
        Using u As New UdpClient(New IPEndPoint(IPAddress.Loopback, 0))
            Return CType(u.Client.LocalEndPoint, IPEndPoint).Port
        End Using
    End Function

    <Fact>
    Public Async Function HostConnectsBackToAGuestThatListens() As Task
        Using host As New HostRoom("Host", New HostOptions With {.LocalOnly = True, .Port = 0, .Password = "pw"})
            Await host.StartAsync()
            Dim l As New TcpListener(IPAddress.Loopback, 0)
            l.Start()
            Try
                Dim port As Integer = CType(l.LocalEndpoint, IPEndPoint).Port
                Dim join As New JsonObject()
                join("k") = "join" : join("j") = "test1"
                join("c") = New JsonArray("127.0.0.1:" & port)
                join("u") = New JsonArray()
                host.HandleJoin(join)
                ' the host reaches us; we act as the guest on the connection it opened
                Using s As Socket = Await l.AcceptSocketAsync().WaitAsync(TimeSpan.FromSeconds(15))
                    Dim peer As PeerConnection = Await SecureChannel.HandshakeAsync(New NetworkStream(s, False), PeerRole.Guest, RoomCode.RoomKey(host.Code, "pw"), CancellationToken.None)
                    Dim welcome As New TaskCompletionSource(Of JsonObject)
                    AddHandler peer.JsonReceived, Sub(p, m) If Json.Str(m, "t") = "welcome" Then welcome.TrySetResult(m)
                    peer.Start()
                    Dim hello As JsonObject = Json.Msg("hello")
                    hello("name") = "Faraway"
                    peer.SendJson(hello)
                    Dim w As JsonObject = Await welcome.Task.WaitAsync(TimeSpan.FromSeconds(10))
                    Assert.True(Json.Int(w, "you") > 0)
                    peer.Close("done")
                End Using
                ' the same join id is not handled twice
                host.HandleJoin(join)
            Finally
                l.Stop()
            End Try
        End Using
    End Function

    <Fact>
    Public Async Function StunIgnoresOtherPackets() As Task
        ' a peer's punch packet arriving first must not be taken for the STUN answer
        Using u As UdpClient = NetUtil.NewUdp()
            Dim port As Integer = CType(u.Client.LocalEndPoint, IPEndPoint).Port
            Using other As New UdpClient()
                Await other.SendAsync(NetUtil.PunchPayload, New IPEndPoint(IPAddress.Loopback, port))
            End Using
            Dim tx As Byte() = New Byte(11) {}
            Dim r = Await u.ReceiveAsync().WaitAsync(TimeSpan.FromSeconds(5))
            Assert.Null(NetUtil.ParseStunResponse(r.Buffer, tx))
        End Using
    End Function
End Class

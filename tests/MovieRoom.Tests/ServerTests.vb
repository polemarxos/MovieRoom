Imports System.Threading
Imports System.Threading.Tasks
Imports MovieRoom
Imports Xunit

Public Class ServerListTests
    <Theory>
    <InlineData("http://152.70.43.48:8085", "http://152.70.43.48:8085")>
    <InlineData(" http://152.70.43.48:8085/ ", "http://152.70.43.48:8085")>
    <InlineData("152.70.43.48:8085", "http://152.70.43.48:8085")>
    <InlineData("ntfy.sh", "https://ntfy.sh")>
    <InlineData("HTTPS://ntfy.sh/", "https://ntfy.sh")>
    <InlineData("https://example.com/ntfy/", "https://example.com/ntfy")>
    <InlineData("localhost:8085", "http://localhost:8085")>
    Public Sub NormalizeServerCleansAddresses(input As String, expected As String)
        Assert.Equal(expected, Signaling.NormalizeServer(input))
    End Sub

    <Theory>
    <InlineData("")>
    <InlineData("   ")>
    <InlineData("ftp://ntfy.sh")>
    <InlineData("https://ntfy.sh/?a=1")>
    <InlineData("http://user:pw@host")>
    <InlineData("http://")>
    Public Sub NormalizeServerRejectsBadAddresses(input As String)
        Assert.Null(Signaling.NormalizeServer(input))
    End Sub

    <Fact>
    Public Sub NewSettingsHaveNtfyAndUseIt()
        Dim s As New AppSettings()
        s.EnsureServers()
        Assert.Single(s.SignalServers)
        Assert.Equal("https://ntfy.sh", s.SignalServer)
    End Sub

    <Fact>
    Public Sub OldSettingWithOwnServerIsKeptInTheList()
        Dim s As New AppSettings With {.SignalServer = "http://10.0.0.5:8085/"}
        s.SignalServers.Add(New SignalServerEntry With {.Name = "ntfy.sh (public)", .Url = "https://ntfy.sh"})
        s.SignalServers.Add(New SignalServerEntry With {.Name = "broken", .Url = "nonsense://x"})
        s.EnsureServers()
        Assert.Equal(2, s.SignalServers.Count)
        Assert.Equal("http://10.0.0.5:8085", s.SignalServer)
        Assert.Contains(s.SignalServers, Function(x) x.Url = "http://10.0.0.5:8085")
    End Sub

    <Fact>
    Public Sub ChosenServerMatchesListEntryWhateverTheSpelling()
        Dim s As New AppSettings With {.SignalServer = "HTTPS://ntfy.sh/"}
        s.EnsureServers()
        Assert.Single(s.SignalServers)
        Assert.Equal("https://ntfy.sh", s.SignalServer)
    End Sub

    <Fact>
    Public Async Function TestServerWorksAgainstALocalNtfy() As Task
        Using ntfy As New FakeNtfy()
            Dim err As String = Await Signaling.TestServerAsync(ntfy.Url, CancellationToken.None)
            Assert.Null(err)
        End Using
    End Function

    <Fact>
    Public Async Function TestServerReportsNoServer() As Task
        Dim err As String = Await Signaling.TestServerAsync("http://127.0.0.1:1", CancellationToken.None)
        Assert.NotNull(err)
    End Function
End Class

Option Strict On
Imports System.Collections.Generic
Imports System.Net
Imports System.Net.Http
Imports System.Net.Sockets
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Xml.Linq

Namespace MovieRoom

    ''' <summary>
    ''' Asks the home router (UPnP Internet Gateway Device) to forward a TCP port to this PC, so friends can connect
    ''' without anyone opening ports by hand. The mapping is removed when the room closes.
    ''' </summary>
    Public Class UpnpPortMapper

        Private Shared ReadOnly ServiceTypes As String() = {
            "urn:schemas-upnp-org:service:WANIPConnection:2",
            "urn:schemas-upnp-org:service:WANIPConnection:1",
            "urn:schemas-upnp-org:service:WANPPPConnection:1"}

        Private ReadOnly _http As New HttpClient() With {.Timeout = TimeSpan.FromSeconds(6)}
        Private _controlUrl As String
        Private _serviceType As String
        Private _mappedPort As Integer

        Public ReadOnly Property ExternalAddress As IPAddress
        Public ReadOnly Property MappedPort As Integer
            Get
                Return _mappedPort
            End Get
        End Property

        ''' <summary>"" when it worked, otherwise why not (shown to the user).</summary>
        Public Async Function MapAsync(internalPort As Integer, ct As CancellationToken) As Task(Of String)
            Try
                Dim location As String = Await DiscoverAsync(ct)
                If location Is Nothing Then Return "No router answered (UPnP may be switched off in the router)."
                Dim xml As String = Await _http.GetStringAsync(location, ct)
                Dim found = FindControlUrl(xml, location)
                If found.ControlUrl Is Nothing Then Return "The router does not offer port forwarding over UPnP."
                _controlUrl = found.ControlUrl
                _serviceType = found.ServiceType

                Dim lan As IPAddress = NetUtil.PrimaryLanAddress()
                If lan Is Nothing Then Return "No local network address."

                ' try the same port first, then a few others if it is taken by another PC
                Dim lastError As String = ""
                For Each ext As Integer In {internalPort, internalPort + 1, internalPort + 7, internalPort + 13, internalPort + 101}
                    Dim body As String =
                        "<NewRemoteHost></NewRemoteHost>" &
                        "<NewExternalPort>" & ext & "</NewExternalPort>" &
                        "<NewProtocol>TCP</NewProtocol>" &
                        "<NewInternalPort>" & internalPort & "</NewInternalPort>" &
                        "<NewInternalClient>" & lan.ToString() & "</NewInternalClient>" &
                        "<NewEnabled>1</NewEnabled>" &
                        "<NewPortMappingDescription>MovieRoom</NewPortMappingDescription>" &
                        "<NewLeaseDuration>0</NewLeaseDuration>"
                    Dim r = Await SoapAsync("AddPortMapping", body, ct)
                    If r.Ok Then
                        _mappedPort = ext
                        Exit For
                    End If
                    lastError = r.Text
                Next
                If _mappedPort = 0 Then Return "The router refused the port forward (" & SoapError(lastError) & ")."

                Dim ipr = Await SoapAsync("GetExternalIPAddress", "", ct)
                If ipr.Ok Then
                    Dim m As Match = Regex.Match(ipr.Text, "<NewExternalIPAddress>\s*([^<\s]+)\s*</NewExternalIPAddress>")
                    Dim a As IPAddress = Nothing
                    If m.Success AndAlso IPAddress.TryParse(m.Groups(1).Value, a) Then _ExternalAddress = a
                End If
                If ExternalAddress IsNot Nothing AndAlso NetUtil.IsPrivateV4(ExternalAddress) Then
                    Return "The port is open on your router, but your internet provider puts the router behind its own network (CGNAT), so it can't be reached from outside."
                End If
                Return ""
            Catch ex As OperationCanceledException When ct.IsCancellationRequested
                Throw
            Catch ex As Exception
                Log.Write("UPnP failed", ex)
                Return "UPnP failed: " & ex.Message
            End Try
        End Function

        Public Async Function UnmapAsync() As Task
            If _mappedPort = 0 OrElse _controlUrl Is Nothing Then Return
            Try
                Using cts As New CancellationTokenSource(3000)
                    Await SoapAsync("DeletePortMapping",
                        "<NewRemoteHost></NewRemoteHost><NewExternalPort>" & _mappedPort & "</NewExternalPort><NewProtocol>TCP</NewProtocol>", cts.Token)
                End Using
            Catch ex As Exception
                Log.Write("UPnP unmap failed", ex)
            End Try
            _mappedPort = 0
        End Function

        Private Shared Function SoapError(text As String) As String
            Dim m As Match = Regex.Match(If(text, ""), "<errorDescription>([^<]*)</errorDescription>")
            If m.Success Then Return m.Groups(1).Value
            Return If(String.IsNullOrEmpty(text), "no answer", "error")
        End Function

        Private Async Function SoapAsync(action As String, body As String, ct As CancellationToken) As Task(Of (Ok As Boolean, Text As String))
            Dim envelope As String =
                "<?xml version=""1.0""?>" &
                "<s:Envelope xmlns:s=""http://schemas.xmlsoap.org/soap/envelope/"" s:encodingStyle=""http://schemas.xmlsoap.org/soap/encoding/"">" &
                "<s:Body><u:" & action & " xmlns:u=""" & _serviceType & """>" & body & "</u:" & action & "></s:Body></s:Envelope>"
            Using req As New HttpRequestMessage(HttpMethod.Post, _controlUrl)
                req.Content = New StringContent(envelope, Encoding.UTF8, "text/xml")
                req.Content.Headers.ContentType.CharSet = "utf-8"
                req.Headers.TryAddWithoutValidation("SOAPAction", """" & _serviceType & "#" & action & """")
                Using resp As HttpResponseMessage = Await _http.SendAsync(req, ct)
                    Dim text As String = Await resp.Content.ReadAsStringAsync(ct)
                    Return (resp.IsSuccessStatusCode, text)
                End Using
            End Using
        End Function

        ''' <summary>SSDP M-SEARCH on the LAN; returns the LOCATION of the first gateway that answers.</summary>
        Private Shared Async Function DiscoverAsync(ct As CancellationToken) As Task(Of String)
            Using udp As New UdpClient(AddressFamily.InterNetwork)
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, True)
                Dim lan As IPAddress = NetUtil.PrimaryLanAddress()
                udp.Client.Bind(New IPEndPoint(If(lan, IPAddress.Any), 0))
                Dim target As New IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900)
                For Each st As String In {"urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:service:WANIPConnection:1", "upnp:rootdevice"}
                    Dim msg As String = "M-SEARCH * HTTP/1.1" & vbCrLf & "HOST: 239.255.255.250:1900" & vbCrLf &
                                        "MAN: ""ssdp:discover""" & vbCrLf & "MX: 2" & vbCrLf & "ST: " & st & vbCrLf & vbCrLf
                    Dim data As Byte() = Encoding.ASCII.GetBytes(msg)
                    Await udp.SendAsync(data, target, ct)
                Next
                Dim until As DateTime = DateTime.UtcNow.AddSeconds(3)
                Dim anyLocation As String = Nothing
                While True
                    Dim left As TimeSpan = until - DateTime.UtcNow
                    If left <= TimeSpan.Zero Then Exit While
                    Using t As New CancellationTokenSource(left)
                        Using linked = CancellationTokenSource.CreateLinkedTokenSource(ct, t.Token)
                            Try
                                Dim r As UdpReceiveResult = Await udp.ReceiveAsync(linked.Token)
                                Dim text As String = Encoding.ASCII.GetString(r.Buffer)
                                Dim loc As String = HeaderValue(text, "LOCATION")
                                If loc Is Nothing Then Continue While
                                Dim st As String = If(HeaderValue(text, "ST"), "")
                                If st.Contains("InternetGatewayDevice") OrElse st.Contains("WANIPConnection") OrElse st.Contains("WANPPPConnection") Then Return loc
                                If anyLocation Is Nothing Then anyLocation = loc
                            Catch ex As OperationCanceledException When Not ct.IsCancellationRequested
                                Exit While
                            End Try
                        End Using
                    End Using
                End While
                Return anyLocation
            End Using
        End Function

        Public Shared Function HeaderValue(response As String, name As String) As String
            For Each line As String In response.Split({vbCrLf, vbLf}, StringSplitOptions.RemoveEmptyEntries)
                Dim i As Integer = line.IndexOf(":"c)
                If i > 0 AndAlso line.Substring(0, i).Trim().Equals(name, StringComparison.OrdinalIgnoreCase) Then
                    Return line.Substring(i + 1).Trim()
                End If
            Next
            Return Nothing
        End Function

        ''' <summary>Finds the WAN connection service in a device description (public for the tests).</summary>
        Public Shared Function FindControlUrl(xml As String, location As String) As (ControlUrl As String, ServiceType As String)
            Dim doc As XDocument = XDocument.Parse(xml)
            Dim baseUrl As String = Nothing
            For Each el As XElement In doc.Descendants()
                If el.Name.LocalName = "URLBase" AndAlso el.Value.Trim() <> "" Then baseUrl = el.Value.Trim()
            Next
            Dim baseUri As New Uri(If(baseUrl, location))
            For Each wanted As String In ServiceTypes
                For Each svc As XElement In doc.Descendants()
                    If svc.Name.LocalName <> "service" Then Continue For
                    Dim st As String = Nothing, ctrl As String = Nothing
                    For Each c As XElement In svc.Elements()
                        If c.Name.LocalName = "serviceType" Then st = c.Value.Trim()
                        If c.Name.LocalName = "controlURL" Then ctrl = c.Value.Trim()
                    Next
                    If st = wanted AndAlso Not String.IsNullOrEmpty(ctrl) Then
                        Return (New Uri(baseUri, ctrl).ToString(), st)
                    End If
                Next
            Next
            Return (Nothing, Nothing)
        End Function
    End Class

End Namespace

Option Strict On
Imports System.Collections.Generic
Imports System.Security.Cryptography
Imports System.Text
Imports System.Text.Json.Nodes

Namespace MovieRoom

    ''' <summary>
    ''' Room codes ("K7PQ-2XMD"), the keys made from them and invite links.
    ''' The code alone finds the room (signalling topic) and decrypts its signalling messages; the code plus the room
    ''' password make the key that every connection must prove it knows (see SecureChannel).
    ''' </summary>
    Public Module RoomCode

        ' no 0/O, 1/I/L, 5/S, 8/B: easy to read out loud and type
        Public Const Alphabet As String = "2346789ACDEFGHJKMNPQRTUVWXYZ"

        Public Function NewCode() As String
            Dim sb As New StringBuilder()
            For i As Integer = 0 To 7
                If i = 4 Then sb.Append("-"c)
                sb.Append(Alphabet(RandomNumberGenerator.GetInt32(Alphabet.Length)))
            Next
            Return sb.ToString()
        End Function

        ''' <summary>Upper-case, spaces and dashes removed, then "XXXX-XXXX". Letters outside the alphabet stay (IsValid rejects them).</summary>
        Public Function Normalize(code As String) As String
            If code Is Nothing Then Return ""
            Dim sb As New StringBuilder()
            For Each ch As Char In code.ToUpperInvariant()
                If Char.IsWhiteSpace(ch) OrElse ch = "-"c Then Continue For
                sb.Append(ch)
            Next
            Dim s As String = sb.ToString()
            If s.Length = 8 Then s = s.Substring(0, 4) & "-" & s.Substring(4)
            Return s
        End Function

        Public Function IsValid(code As String) As Boolean
            Dim n As String = Normalize(code)
            If n.Length <> 9 OrElse n(4) <> "-"c Then Return False
            For i As Integer = 0 To 8
                If i = 4 Then Continue For
                If Alphabet.IndexOf(n(i)) < 0 Then Return False
            Next
            Return True
        End Function

        Private Function Hex(data As Byte()) As String
            Return Convert.ToHexString(data).ToLowerInvariant()
        End Function

        ''' <summary>Signalling topic name: nobody can guess it without the code.</summary>
        Public Function Topic(code As String) As String
            Dim h As Byte() = SHA256.HashData(Encoding.UTF8.GetBytes("movieroom-topic|" & Normalize(code)))
            Return "movieroom-" & Hex(h).Substring(0, 32)
        End Function

        ''' <summary>Key for signalling messages (needs only the code).</summary>
        Public Function SignalKey(code As String) As Byte()
            Return HKDF.DeriveKey(HashAlgorithmName.SHA256, Encoding.UTF8.GetBytes(Normalize(code)), 32,
                                  Encoding.UTF8.GetBytes("movieroom-signal-salt"), Encoding.UTF8.GetBytes("signal-v1"))
        End Function

        ''' <summary>Pre-shared key of a room: code + password (slow on purpose, so passwords can't be guessed fast).</summary>
        Public Function RoomKey(code As String, password As String) As Byte()
            Dim secret As Byte() = Encoding.UTF8.GetBytes(Normalize(code) & vbLf & If(password, ""))
            Return Rfc2898DeriveBytes.Pbkdf2(secret, Encoding.UTF8.GetBytes("movieroom-room-v1"), 60000, HashAlgorithmName.SHA256, 32)
        End Function

        ' ---------- AES-GCM box for signalling ----------

        ''' <summary>nonce(12) | ciphertext | tag(16), base64.</summary>
        Public Function Seal(key As Byte(), plain As String) As String
            Dim pt As Byte() = Encoding.UTF8.GetBytes(plain)
            Dim nonce As Byte() = RandomNumberGenerator.GetBytes(12)
            Dim ct(pt.Length - 1) As Byte
            Dim tag(15) As Byte
            Using g As New AesGcm(key, 16)
                g.Encrypt(nonce, pt, ct, tag)
            End Using
            Dim all(12 + ct.Length + 16 - 1) As Byte
            Buffer.BlockCopy(nonce, 0, all, 0, 12)
            Buffer.BlockCopy(ct, 0, all, 12, ct.Length)
            Buffer.BlockCopy(tag, 0, all, 12 + ct.Length, 16)
            Return Convert.ToBase64String(all)
        End Function

        ''' <summary>Nothing when it isn't valid for this key.</summary>
        Public Function Open(key As Byte(), sealedText As String) As String
            Try
                Dim all As Byte() = Convert.FromBase64String(sealedText.Trim())
                If all.Length < 28 Then Return Nothing
                Dim nonce(11) As Byte, tag(15) As Byte
                Dim ct(all.Length - 28 - 1) As Byte
                Buffer.BlockCopy(all, 0, nonce, 0, 12)
                Buffer.BlockCopy(all, 12, ct, 0, ct.Length)
                Buffer.BlockCopy(all, 12 + ct.Length, tag, 0, 16)
                Dim pt(ct.Length - 1) As Byte
                Using g As New AesGcm(key, 16)
                    g.Decrypt(nonce, ct, tag, pt)
                End Using
                Return Encoding.UTF8.GetString(pt)
            Catch
                Return Nothing
            End Try
        End Function

        ' ---------- invite links ----------

        Public Const InvitePrefix As String = "MR1."

        ''' <summary>An invite carries the code and the host's addresses, so a guest can connect without the signalling service.</summary>
        Public Function MakeInvite(code As String, candidates As IEnumerable(Of String)) As String
            Dim o As New JsonObject()
            o("c") = Normalize(code)
            Dim arr As New JsonArray()
            For Each c As String In candidates
                arr.Add(c)
            Next
            o("a") = arr
            Return InvitePrefix & Base64Url(Encoding.UTF8.GetBytes(o.ToJsonString()))
        End Function

        ''' <summary>Reads a code or an invite. Returns False when it is neither.</summary>
        Public Function ParseJoinText(text As String, ByRef code As String, ByRef candidates As List(Of String)) As Boolean
            candidates = New List(Of String)()
            code = ""
            If text Is Nothing Then Return False
            Dim t As String = text.Trim()
            Dim at As Integer = t.IndexOf(InvitePrefix, StringComparison.OrdinalIgnoreCase)
            If at >= 0 Then
                Try
                    Dim raw As String = t.Substring(at + InvitePrefix.Length).Trim()
                    Dim sp As Integer = raw.IndexOfAny({" "c, ChrW(10), ChrW(13)})
                    If sp > 0 Then raw = raw.Substring(0, sp)
                    Dim o As JsonObject = TryCast(JsonNode.Parse(Encoding.UTF8.GetString(FromBase64Url(raw))), JsonObject)
                    If o Is Nothing Then Return False
                    code = Normalize(CStr(o("c")))
                    Dim arr As JsonArray = TryCast(o("a"), JsonArray)
                    If arr IsNot Nothing Then
                        For Each n As JsonNode In arr
                            If n IsNot Nothing Then candidates.Add(n.GetValue(Of String)())
                        Next
                    End If
                    Return IsValid(code)
                Catch
                    Return False
                End Try
            End If
            code = Normalize(t)
            Return IsValid(code)
        End Function

        Public Function Base64Url(data As Byte()) As String
            Return Convert.ToBase64String(data).TrimEnd("="c).Replace("+"c, "-"c).Replace("/"c, "_"c)
        End Function

        Public Function FromBase64Url(s As String) As Byte()
            Dim t As String = s.Replace("-"c, "+"c).Replace("_"c, "/"c)
            Select Case t.Length Mod 4
                Case 2 : t &= "=="
                Case 3 : t &= "="
            End Select
            Return Convert.FromBase64String(t)
        End Function
    End Module

End Namespace

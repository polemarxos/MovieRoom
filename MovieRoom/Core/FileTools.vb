Option Strict On
Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text

Namespace MovieRoom

    Public Module FileTools

        ''' <summary>
        ''' Quick identity of a movie file: its size plus a hash of three 1 MB pieces (start, middle, end). Used in Sync
        ''' mode to check that a guest picked the same file as the host without reading gigabytes.
        ''' </summary>
        Public Function Fingerprint(path As String) As String
            Using fs As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete, 1 << 16)
                Return Fingerprint(fs)
            End Using
        End Function

        Public Function Fingerprint(s As Stream) As String
            Const Piece As Integer = 1 << 20
            Dim len As Long = s.Length
            Using sha As IncrementalHash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
                sha.AppendData(BitConverter.GetBytes(len))
                Dim buf(Piece - 1) As Byte
                For Each start As Long In {0L, Math.Max(0L, len \ 2 - Piece \ 2), Math.Max(0L, len - Piece)}
                    s.Position = start
                    Dim want As Integer = CInt(Math.Min(Piece, len - start))
                    Dim got As Integer = 0
                    While got < want
                        Dim n As Integer = s.Read(buf, got, want - got)
                        If n <= 0 Then Exit While
                        got += n
                    End While
                    sha.AppendData(buf, 0, got)
                Next
                Return Convert.ToHexString(sha.GetHashAndReset()).Substring(0, 24).ToLowerInvariant()
            End Using
        End Function

        Private _codePagesRegistered As Boolean

        ''' <summary>
        ''' Reads a subtitle file into text: UTF-8 / UTF-16 when the file says so or is valid UTF-8, otherwise the given
        ''' code page (0 = this PC's ANSI code page, e.g. 1253 on Greek Windows).
        ''' </summary>
        Public Function DecodeSubtitle(data As Byte(), Optional fallbackCodePage As Integer = 0) As String
            If data.Length >= 3 AndAlso data(0) = &HEF AndAlso data(1) = &HBB AndAlso data(2) = &HBF Then Return Encoding.UTF8.GetString(data, 3, data.Length - 3)
            If data.Length >= 2 AndAlso data(0) = &HFF AndAlso data(1) = &HFE Then Return Encoding.Unicode.GetString(data, 2, data.Length - 2)
            If data.Length >= 2 AndAlso data(0) = &HFE AndAlso data(1) = &HFF Then Return Encoding.BigEndianUnicode.GetString(data, 2, data.Length - 2)
            Try
                Return New UTF8Encoding(False, True).GetString(data)
            Catch ex As DecoderFallbackException
            End Try
            If Not _codePagesRegistered Then
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)
                _codePagesRegistered = True
            End If
            Dim cp As Integer = If(fallbackCodePage > 0, fallbackCodePage, CultureInfo.CurrentCulture.TextInfo.ANSICodePage)
            If cp <= 0 OrElse cp = 65001 Then cp = 1253
            Try
                Return Encoding.GetEncoding(cp).GetString(data)
            Catch
                Return Encoding.Latin1.GetString(data)
            End Try
        End Function

        Public ReadOnly SubtitleExtensions As String() = {".srt", ".ass", ".ssa", ".vtt", ".sub"}

        Public ReadOnly VideoExtensions As String() = {".mkv", ".mp4", ".avi", ".mov", ".m4v", ".webm", ".ts", ".m2ts", ".wmv", ".flv", ".mpg", ".mpeg", ".ogv"}

        ''' <summary>A name that is safe as a file name (for subtitle files written to the temp folder).</summary>
        Public Function SafeFileName(name As String) As String
            Dim sb As New StringBuilder()
            For Each c As Char In If(name, "")
                If Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 OrElse c = "\"c OrElse c = "/"c OrElse c = ":"c Then
                    sb.Append("_"c)
                Else
                    sb.Append(c)
                End If
            Next
            Dim s As String = sb.ToString().Trim()
            If s = "" Then s = "file"
            If s.Length > 80 Then s = s.Substring(0, 80)
            Return s
        End Function
    End Module

End Namespace

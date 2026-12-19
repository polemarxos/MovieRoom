Option Strict On
Imports System.IO

Namespace MovieRoom

    ''' <summary>Where things live: tools next to the app, settings and logs in the user's AppData.</summary>
    Public Module AppPaths

        ''' <summary>Folder of MovieRoom.exe.</summary>
        Public Function AppFolder() As String
            Dim p As String = Environment.ProcessPath
            If String.IsNullOrEmpty(p) Then Return AppContext.BaseDirectory
            Return Path.GetDirectoryName(p)
        End Function

        ''' <summary>Every downloaded tool (mpv, 7zr) goes into "tools" next to the app.</summary>
        Public Function ToolsFolder() As String
            Return Path.Combine(AppFolder(), "tools")
        End Function

        ''' <summary>%APPDATA%\MovieRoom (settings, input.conf).</summary>
        Public Function DataFolder() As String
            Dim d As String = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MovieRoom")
            Directory.CreateDirectory(d)
            Return d
        End Function

        ''' <summary>%TEMP%\MovieRoom (subtitle files received from the host).</summary>
        Public Function TempFolder() As String
            Dim d As String = Path.Combine(Path.GetTempPath(), "MovieRoom")
            Directory.CreateDirectory(d)
            Return d
        End Function
    End Module

    ''' <summary>Small rolling log file (log.txt in the data folder, cut to the last 512 KB at start).</summary>
    Public Module Log
        Private ReadOnly Gate As New Object()
        Private _file As String

        Private Function FilePath() As String
            If _file Is Nothing Then
                Try
                    _file = Path.Combine(DataFolder(), "log.txt")
                    Dim fi As New FileInfo(_file)
                    If fi.Exists AndAlso fi.Length > 512 * 1024 Then
                        Dim all As Byte() = File.ReadAllBytes(_file)
                        Dim keep As Integer = 256 * 1024
                        Dim tail(keep - 1) As Byte
                        Array.Copy(all, all.Length - keep, tail, 0, keep)
                        File.WriteAllBytes(_file, tail)
                    End If
                Catch
                    _file = Path.Combine(Path.GetTempPath(), "MovieRoom-log.txt")
                End Try
            End If
            Return _file
        End Function

        Public Sub Write(message As String, Optional ex As Exception = Nothing)
            Try
                Dim line As String = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") & "  " & message
                If ex IsNot Nothing Then line &= " | " & ex.GetType().Name & ": " & ex.Message
                SyncLock Gate
                    File.AppendAllText(FilePath(), line & Environment.NewLine)
                End SyncLock
            Catch
            End Try
        End Sub
    End Module

End Namespace

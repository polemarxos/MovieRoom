Option Strict On
Imports System.Collections.Generic
Imports NAudio.Codecs
Imports NAudio.Wave
Imports NAudio.Wave.SampleProviders

Namespace MovieRoom

    ''' <summary>
    ''' Push-to-talk voice: the microphone is only open while the talk key/button is held. 16 kHz mono, μ-law
    ''' (128 kbit/s per speaker). Everyone's voice is mixed and played on the default output.
    ''' </summary>
    Public Class VoiceChat
        Implements IDisposable

        Public Shared ReadOnly Format As New WaveFormat(16000, 16, 1)
        Private ReadOnly _room As Room
        Private _wave As WaveInEvent
        Private _out As WaveOutEvent
        Private ReadOnly _mixer As New MixingSampleProvider(WaveFormat.CreateIeeeFloatWaveFormat(16000, 1)) With {.ReadFully = True}
        Private ReadOnly _voices As New Dictionary(Of Integer, BufferedWaveProvider)
        Private ReadOnly _gate As New Object()
        Private _talking As Boolean
        Private _outputFailed As Boolean
        Public Property Volume As Single = 1.0F

        Public Event TalkingChanged(talking As Boolean)

        Public Sub New(room As Room)
            _room = room
        End Sub

        Public ReadOnly Property Talking As Boolean
            Get
                Return _talking
            End Get
        End Property

        Public Shared Function MicrophoneNames() As List(Of String)
            Dim names As New List(Of String)
            Try
                For i As Integer = 0 To WaveInEvent.DeviceCount - 1
                    names.Add(WaveInEvent.GetCapabilities(i).ProductName)
                Next
            Catch
            End Try
            Return names
        End Function

        Private Sub EnsureOutput()
            If _out IsNot Nothing OrElse _outputFailed Then Return
            Try
                _out = New WaveOutEvent() With {.DesiredLatency = 120}
                _out.Init(_mixer)
                _out.Play()
            Catch ex As Exception
                Log.Write("Voice output failed", ex)
                _out = Nothing
                _outputFailed = True         ' no speakers: don't try again for every voice packet
            End Try
        End Sub

        ''' <summary>Starts sending the microphone (returns False when there is none).</summary>
        Public Function StartTalking(deviceNumber As Integer) As Boolean
            If _talking Then Return True
            Try
                If WaveInEvent.DeviceCount = 0 Then Return False
                _wave = New WaveInEvent() With {.WaveFormat = Format, .BufferMilliseconds = 40, .NumberOfBuffers = 3,
                                                .DeviceNumber = Math.Max(0, Math.Min(deviceNumber, WaveInEvent.DeviceCount - 1))}
                AddHandler _wave.DataAvailable, AddressOf OnMic
                _wave.StartRecording()
                _talking = True
                RaiseEvent TalkingChanged(True)
                Return True
            Catch ex As Exception
                Log.Write("Microphone failed", ex)
                StopTalking()
                Return False
            End Try
        End Function

        Public Sub StopTalking()
            Dim w As WaveInEvent = _wave
            _wave = Nothing
            If w IsNot Nothing Then
                Try
                    RemoveHandler w.DataAvailable, AddressOf OnMic
                    w.StopRecording()
                    w.Dispose()
                Catch
                End Try
            End If
            If _talking Then
                _talking = False
                RaiseEvent TalkingChanged(False)
            End If
        End Sub

        Private Sub OnMic(sender As Object, e As WaveInEventArgs)
            If Not _talking OrElse e.BytesRecorded < 2 Then Return
            Dim n As Integer = e.BytesRecorded \ 2
            Dim enc(n - 1) As Byte
            For i As Integer = 0 To n - 1
                enc(i) = MuLawEncoder.LinearToMuLawSample(BitConverter.ToInt16(e.Buffer, i * 2))
            Next
            Try
                _room.SendVoice(enc)
            Catch ex As Exception
                Log.Write("Sending voice failed", ex)
            End Try
        End Sub

        ''' <summary>Voice from another member (μ-law bytes).</summary>
        Public Sub Receive(memberId As Integer, data As Byte())
            EnsureOutput()
            If _out Is Nothing Then Return
            Dim buf As BufferedWaveProvider = Nothing
            SyncLock _gate
                If Not _voices.TryGetValue(memberId, buf) Then
                    buf = New BufferedWaveProvider(Format) With {.DiscardOnBufferOverflow = True, .BufferDuration = TimeSpan.FromSeconds(1.5), .ReadFully = True}
                    _voices(memberId) = buf
                    Dim vol As New VolumeSampleProvider(buf.ToSampleProvider())
                    vol.Volume = Volume
                    _mixer.AddMixerInput(vol)
                End If
            End SyncLock
            Dim pcm(data.Length * 2 - 1) As Byte
            For i As Integer = 0 To data.Length - 1
                Dim s As Short = MuLawDecoder.MuLawToLinearSample(data(i))
                pcm(i * 2) = CByte(s And &HFF)
                pcm(i * 2 + 1) = CByte((s >> 8) And &HFF)
            Next
            ' don't let a voice fall far behind (more than 0.6 s queued): drop the backlog
            If buf.BufferedDuration.TotalMilliseconds > 600 Then buf.ClearBuffer()
            buf.AddSamples(pcm, 0, pcm.Length)
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            StopTalking()
            Try
                _out?.Stop()
                _out?.Dispose()
            Catch
            End Try
            _out = Nothing
        End Sub
    End Class

End Namespace

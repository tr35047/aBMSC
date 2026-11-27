Option Strict On

Imports NAudio.Wave
Imports System.Threading
Imports ABMSC.Audio

' Pitch-preserving time stretch. Output-frame segments keep already queued audio
' and the display on the same timeline during live tempo changes.
Public Class PlaybackRateProvider
    Implements IWaveProvider

    Private Structure RateSegment
        Public OutputStart As Long
        Public SourceStart As Double
        Public Rate As Double
    End Structure

    Private ReadOnly source As IWaveProvider
    Private requestedRate As Double = 1
    Private segments As RateSegment()
    Private renderedFrames As Long
    Private sourcePosition As Double
    Private inputEnd As Long
    Private ended As Boolean
    Private processor As TempoProcessor
    Private bufferedRate As Double = 1
    Private ReadOnly inputBuffer(2047) As Byte
    Private ReadOnly inputSamples(1023) As Single
    Private ReadOnly silence(1023) As Single
    Private outputSamples As Single() = {}

    Public Sub New(ByVal source As IWaveProvider, Optional ByVal startFrame As Long = 0)
        If source Is Nothing Then Throw New ArgumentNullException("source")
        If source.WaveFormat.Encoding <> WaveFormatEncoding.Pcm OrElse source.WaveFormat.BitsPerSample <> 16 OrElse source.WaveFormat.Channels <> 2 Then
            Throw New ArgumentException("Stereo PCM16 required", "source")
        End If
        Me.source = source
        sourcePosition = startFrame
        inputEnd = startFrame
        segments = New RateSegment() {New RateSegment With {.SourceStart = startFrame, .Rate = 1}}
    End Sub

    Public Property Rate As Double
        Get
            Return Interlocked.CompareExchange(requestedRate, 0, 0)
        End Get
        Set(ByVal value As Double)
            If Double.IsNaN(value) OrElse value < 0.1 OrElse value > 1 Then Throw New ArgumentOutOfRangeException("value")
            Interlocked.Exchange(requestedRate, value)
        End Set
    End Property

    Public ReadOnly Property WaveFormat As WaveFormat Implements IWaveProvider.WaveFormat
        Get
            Return source.WaveFormat
        End Get
    End Property

    Public ReadOnly Property RenderedOutputFrames As Long
        Get
            Return Interlocked.Read(renderedFrames)
        End Get
    End Property

    Public Function SourceFrameAt(ByVal outputFrame As Double) As Double
        outputFrame = Math.Max(0, Math.Min(RenderedOutputFrames, outputFrame))
        Dim snapshot As RateSegment() = Interlocked.CompareExchange(segments, Nothing, Nothing)
        Dim lo As Integer = 0
        Dim hi As Integer = snapshot.Length - 1
        While lo < hi
            Dim mid As Integer = (lo + hi + 1) \ 2
            If snapshot(mid).OutputStart <= outputFrame Then lo = mid Else hi = mid - 1
        End While
        Dim segment As RateSegment = snapshot(lo)
        Return segment.SourceStart + (outputFrame - segment.OutputStart) * segment.Rate
    End Function

    Private Sub RecordOutput(ByVal frames As Integer, ByVal blockRate As Double)
        Dim snapshot As RateSegment() = segments
        If snapshot(snapshot.Length - 1).Rate <> blockRate Then
            Dim updated(snapshot.Length) As RateSegment
            Array.Copy(snapshot, updated, snapshot.Length)
            updated(snapshot.Length) = New RateSegment With {.OutputStart = renderedFrames, .SourceStart = sourcePosition, .Rate = blockRate}
            Interlocked.Exchange(segments, updated)
        End If
        sourcePosition += frames * blockRate
        Interlocked.Exchange(renderedFrames, renderedFrames + frames)
    End Sub

    Private Sub PrepareOutput()
        ' Apply new tempo only after output generated at the previous tempo drains.
        ' Preserve SoundTouch's overlap/input history instead of resetting mid-note.
        bufferedRate = Rate
        processor.Tempo = bufferedRate
        While processor.AvailableFrames = 0
            If ended Then
                If sourcePosition >= inputEnd - 0.0000001 Then Exit While
                ' SoundTouch's Flush estimates duration from the tempo when input
                ' was submitted. That is wrong after buffered input changes tempo.
                ' Push the overlap tail out, then trim to our audible source clock.
                processor.Put(silence, silence.Length \ 2)
                Continue While
            End If
            Dim count As Integer = source.Read(inputBuffer, 0, inputBuffer.Length)
            If count = 0 Then
                ended = True
            Else
                inputEnd += count \ 4
                For i As Integer = 0 To count \ 2 - 1
                    inputSamples(i) = BitConverter.ToInt16(inputBuffer, i * 2) / 32768.0F
                Next
                processor.Put(inputSamples, count \ 4)
            End If
        End While
    End Sub

    Public Function Read(ByVal buffer As Byte(), ByVal offset As Integer, ByVal count As Integer) As Integer Implements IWaveProvider.Read
        If buffer Is Nothing Then Throw New ArgumentNullException("buffer")
        If offset < 0 OrElse count < 0 OrElse offset > buffer.Length - count Then Throw New ArgumentOutOfRangeException("count")
        Dim frames As Integer = count \ 4
        If frames = 0 Then Return 0
        If processor Is Nothing Then
            If Rate = 1 Then
                ' Normal-speed playback retains its original PCM and zero DSP lookahead.
                Dim readBytes As Integer = source.Read(buffer, offset, frames * 4)
                inputEnd += readBytes \ 4
                RecordOutput(readBytes \ 4, 1)
                Return readBytes
            End If
            processor = New TempoProcessor(WaveFormat.SampleRate, Rate)
        End If
        If outputSamples.Length < frames * 2 Then Array.Resize(outputSamples, frames * 2)
        Dim written As Integer = 0
        While written < frames
            If processor.AvailableFrames = 0 Then PrepareOutput()
            Dim wanted As Integer = frames - written
            If ended Then wanted = CInt(Math.Min(wanted, Math.Ceiling(Math.Max(0, inputEnd - sourcePosition) / bufferedRate - 0.0000001)))
            If wanted <= 0 Then Exit While
            Dim received As Integer = processor.Receive(outputSamples, wanted)
            If received = 0 Then Exit While
            For i As Integer = 0 To received * 2 - 1
                Dim value As Integer = CInt(Math.Round(Math.Max(-1.0, Math.Min(1.0, CDbl(outputSamples(i)))) * 32768))
                value = Math.Max(-32768, Math.Min(32767, value))
                Dim target As Integer = offset + written * 4 + i * 2
                buffer(target) = CByte(value And 255)
                buffer(target + 1) = CByte((value >> 8) And 255)
            Next
            RecordOutput(received, bufferedRate)
            written += received
        End While
        Return written * 4
    End Function
End Class

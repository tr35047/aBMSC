Option Strict On

Imports NAudio.Wave
Imports System.Threading
Imports ABMSC.Audio

' Pitch-preserving time stretch. Output-frame segments keep already queued audio
' and the display on the same timeline during live tempo changes.
Public Class PlaybackRateProvider
    Implements IWaveProvider, ISampleProvider

    Private Structure RateSegment
        Public OutputStart As Long
        Public SourceStart As Double
        Public Rate As Double
    End Structure

    Private ReadOnly source As IWaveProvider
    Private ReadOnly sampleSource As ISampleProvider
    Private ReadOnly sampleFormat As WaveFormat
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
    Private ReadOnly processorOutput(1023) As Single
    Private outputSamples As Single() = {}

    Public Sub New(ByVal source As IWaveProvider, Optional ByVal startFrame As Long = 0)
        If source Is Nothing Then Throw New ArgumentNullException("source")
        If source.WaveFormat.Encoding <> WaveFormatEncoding.Pcm OrElse source.WaveFormat.BitsPerSample <> 16 OrElse source.WaveFormat.Channels <> 2 Then
            Throw New ArgumentException("Stereo PCM16 required", "source")
        End If
        Me.source = source
        sampleSource = TryCast(source, ISampleProvider)
        sampleFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 2)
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

    Private ReadOnly Property FloatWaveFormat As WaveFormat Implements ISampleProvider.WaveFormat
        Get
            Return sampleFormat
        End Get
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
            Dim samples As Integer = ReadSource(inputSamples, 0, inputSamples.Length)
            If samples = 0 Then
                ended = True
            Else
                inputEnd += samples \ 2
                processor.Put(inputSamples, samples \ 2)
            End If
        End While
    End Sub

    Private Function ReadSource(ByVal buffer As Single(), ByVal offset As Integer, ByVal count As Integer) As Integer
        If sampleSource IsNot Nothing Then Return sampleSource.Read(buffer, offset, count)
        Dim bytes As Integer = source.Read(inputBuffer, 0, Math.Min(count * 2, inputBuffer.Length))
        ' PCM is only needed for external/legacy providers. Chart mixing stays
        ' float so overloads are never clipped before the time stretcher.
        If buffer Is inputSamples AndAlso offset = 0 Then
            AudioSamples.DecodePcm16(inputBuffer, buffer, bytes \ 2)
        Else
            AudioSamples.DecodePcm16(inputBuffer, inputSamples, bytes \ 2)
            Array.Copy(inputSamples, 0, buffer, offset, bytes \ 2)
        End If
        Return bytes \ 2
    End Function

    Public Function Read(ByVal buffer As Byte(), ByVal offset As Integer, ByVal count As Integer) As Integer Implements IWaveProvider.Read
        If buffer Is Nothing Then Throw New ArgumentNullException("buffer")
        If offset < 0 OrElse count < 0 OrElse offset > buffer.Length - count Then Throw New ArgumentOutOfRangeException("count")
        Dim frames As Integer = count \ 4
        If frames = 0 Then Return 0
        If processor Is Nothing AndAlso sampleSource Is Nothing Then
            If Rate = 1 Then
                ' Normal-speed playback retains its original PCM and zero DSP lookahead.
                Dim readBytes As Integer = source.Read(buffer, offset, frames * 4)
                inputEnd += readBytes \ 4
                RecordOutput(readBytes \ 4, 1)
                Return readBytes
            End If
        End If
        If outputSamples.Length < frames * 2 Then Array.Resize(outputSamples, frames * 2)
        Dim samples As Integer = Read(outputSamples, 0, frames * 2)
        AudioSamples.EncodePcm16(outputSamples, samples, buffer, offset)
        Return samples * 2
    End Function

    Public Function Read(ByVal buffer As Single(), ByVal offset As Integer, ByVal count As Integer) As Integer Implements ISampleProvider.Read
        If buffer Is Nothing Then Throw New ArgumentNullException("buffer")
        If offset < 0 OrElse count < 0 OrElse offset > buffer.Length - count Then Throw New ArgumentOutOfRangeException("count")
        Dim frames As Integer = count \ 2
        If frames = 0 Then Return 0
        If processor Is Nothing Then
            Dim initialRate As Double = Rate
            If initialRate = 1 Then
                Dim samples As Integer = ReadSource(buffer, offset, frames * 2)
                inputEnd += samples \ 2
                RecordOutput(samples \ 2, 1)
                Return samples
            End If
            processor = New TempoProcessor(WaveFormat.SampleRate, initialRate)
        End If
        Dim written As Integer = 0
        While written < frames
            If processor.AvailableFrames = 0 Then PrepareOutput()
            Dim wanted As Integer = frames - written
            If ended Then wanted = CInt(Math.Min(wanted, Math.Ceiling(Math.Max(0, inputEnd - sourcePosition) / bufferedRate - 0.0000001)))
            If wanted <= 0 Then Exit While
            Dim received As Integer = processor.Receive(processorOutput, Math.Min(wanted, processorOutput.Length \ 2))
            If received = 0 Then Exit While
            Array.Copy(processorOutput, 0, buffer, offset + written * 2, received * 2)
            RecordOutput(received, bufferedRate)
            written += received
        End While
        Return written * 2
    End Function
End Class

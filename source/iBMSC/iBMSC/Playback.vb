Option Strict On

Imports NAudio.Wave
Imports NAudio.Wave.SampleProviders
Imports ABMSC.Audio

' Positions use BMS ticks: 48 ticks per quarter note. STOP values use the same unit.
Public Structure PlaybackNote
    Public Position As Double
    Public Kind As Integer ' 0: sound, 1: BPM, 2: STOP
    Public Value As Double
    Public SampleId As Integer
    Public ColumnIndex As Integer
End Structure

Public Class PlaybackTimeline
    Private Structure Segment
        Public Position As Double
        Public BeforeStop As Double
        Public AfterStop As Double
        Public SecondsPerTick As Double
    End Structure

    Private ReadOnly segments As New List(Of Segment)
    Public ReadOnly Notes As PlaybackNote()
    Public ReadOnly EndPosition As Double

    Public Sub New(ByVal source As PlaybackNote(), ByVal initialBpm As Double, ByVal lastPosition As Double)
        If initialBpm <= 0 OrElse Double.IsNaN(initialBpm) OrElse Double.IsInfinity(initialBpm) Then Throw New InvalidDataException("BPM 无效")
        Notes = CType(source.Clone(), PlaybackNote())
        Array.Sort(Notes, Function(a, b) a.Position.CompareTo(b.Position))
        EndPosition = Math.Max(0, lastPosition)
        Dim position As Double = 0
        Dim seconds As Double = 0
        Dim rate As Double = 60.0 / (initialBpm * 48.0)
        segments.Add(New Segment With {.Position = 0, .SecondsPerTick = rate})
        Dim i As Integer = 0
        While i < Notes.Length
            Dim p As Double = Notes(i).Position
            If p < 0 OrElse Double.IsNaN(p) OrElse Double.IsInfinity(p) Then Throw New InvalidDataException("音符位置无效")
            seconds += (p - position) * rate
            position = p
            Dim beforeStop As Double = seconds
            Dim j As Integer = i
            While j < Notes.Length AndAlso Notes(j).Position = p
                If Notes(j).Kind = 1 Then
                    If Notes(j).Value <= 0 OrElse Double.IsNaN(Notes(j).Value) OrElse Double.IsInfinity(Notes(j).Value) Then Throw New InvalidDataException("BPM 无效")
                    rate = 60.0 / (Notes(j).Value * 48.0)
                End If
                j += 1
            End While
            For n As Integer = i To j - 1
                If Notes(n).Kind = 2 Then
                    If Notes(n).Value < 0 OrElse Double.IsNaN(Notes(n).Value) OrElse Double.IsInfinity(Notes(n).Value) Then Throw New InvalidDataException("STOP 无效")
                    seconds += Notes(n).Value * rate
                End If
            Next
            segments.Add(New Segment With {.Position = p, .BeforeStop = beforeStop, .AfterStop = seconds, .SecondsPerTick = rate})
            i = j
        End While
    End Sub

    Public Function TimeAt(ByVal position As Double) As Double
        Dim lo As Integer = 0
        Dim hi As Integer = segments.Count - 1
        While lo < hi
            Dim mid As Integer = (lo + hi + 1) \ 2
            If segments(mid).Position <= position Then lo = mid Else hi = mid - 1
        End While
        Dim s As Segment = segments(lo)
        If position = s.Position Then Return s.BeforeStop
        Return s.AfterStop + (position - s.Position) * s.SecondsPerTick
    End Function

    Public Function PositionAt(ByVal seconds As Double) As Double
        Dim lo As Integer = 0
        Dim hi As Integer = segments.Count - 1
        While lo < hi
            Dim mid As Integer = (lo + hi + 1) \ 2
            If segments(mid).BeforeStop <= seconds Then lo = mid Else hi = mid - 1
        End While
        Dim s As Segment = segments(lo)
        Return Math.Max(0, s.Position + Math.Max(0, seconds - s.AfterStop) / s.SecondsPerTick)
    End Function

    Public ReadOnly Property EndSeconds As Double
        Get
            Dim s As Segment = segments(segments.Count - 1)
            Return s.AfterStop + Math.Max(0, EndPosition - s.Position) * s.SecondsPerTick
        End Get
    End Property
End Class

Public Class PlaybackSampleCache
    Private Class Entry
        Public Stamp As DateTime
        Public Length As Long
        Public Samples As Single()
    End Class
    Private ReadOnly entries As New Dictionary(Of String, Entry)(StringComparer.OrdinalIgnoreCase)
    Private totalBytes As Long
    Private Const MaxBytes As Long = 536870912

    Public Sub Clear()
        SyncLock entries
            entries.Clear()
            totalBytes = 0
        End SyncLock
    End Sub

    Public Shared Function Resolve(ByVal directory As String, ByVal name As String) As String
        If String.IsNullOrWhiteSpace(name) Then Return Nothing
        Dim file As String = Path.GetFullPath(Path.Combine(directory, name.Trim()))
        If IO.File.Exists(file) Then Return file
        For Each extension As String In New String() {".wav", ".ogg", ".mp3"}
            Dim alternative As String = Path.ChangeExtension(file, extension)
            If IO.File.Exists(alternative) Then Return alternative
        Next
        Return Nothing
    End Function

    Public Function Load(ByVal file As String) As Single()
        SyncLock entries
            Dim info As New FileInfo(file)
            Dim entry As Entry = Nothing
            If entries.TryGetValue(file, entry) Then
                If entry.Stamp = info.LastWriteTimeUtc AndAlso entry.Length = info.Length Then Return entry.Samples
                totalBytes -= CLng(entry.Samples.Length) * 4
                entries.Remove(file)
            End If
            Dim source As ISampleProvider
            Dim reader As IDisposable
            If String.Equals(Path.GetExtension(file), ".ogg", StringComparison.OrdinalIgnoreCase) Then
                Dim vorbis As New VorbisSource(file)
                source = vorbis
                reader = vorbis
            Else
                Dim audio As New AudioFileReader(file)
                source = audio
                reader = audio
            End If
            Using reader
                If source.WaveFormat.Channels = 1 Then source = New MonoToStereoSampleProvider(source)
                If source.WaveFormat.Channels <> 2 Then Throw New InvalidDataException("仅支持单声道和立体声：" & Path.GetFileName(file))
                If source.WaveFormat.SampleRate <> PlaybackMixer.SampleRate Then source = New WdlResamplingSampleProvider(source, PlaybackMixer.SampleRate)
                Dim data As New List(Of Single)
                Dim block(8191) As Single
                Dim count As Integer
                Do
                    count = source.Read(block, 0, block.Length)
                    If count = 0 Then Exit Do
                    If (CLng(data.Count) + count) * 4 + totalBytes > MaxBytes Then Throw New InvalidDataException("音频缓存已满")
                    For i As Integer = 0 To count - 1
                        data.Add(block(i))
                    Next
                Loop
                Dim samples As Single() = data.ToArray()
                entries.Add(file, New Entry With {.Stamp = info.LastWriteTimeUtc, .Length = info.Length, .Samples = samples})
                totalBytes += CLng(samples.Length) * 4
                Return samples
            End Using
        End SyncLock
    End Function

    Private Class VorbisSource
        Implements ISampleProvider, IDisposable
        Private ReadOnly reader As NVorbis.VorbisReader
        Private ReadOnly format As WaveFormat
        Public Sub New(ByVal file As String)
            reader = New NVorbis.VorbisReader(file)
            format = WaveFormat.CreateIeeeFloatWaveFormat(reader.SampleRate, reader.Channels)
        End Sub
        Public ReadOnly Property WaveFormat As WaveFormat Implements ISampleProvider.WaveFormat
            Get
                Return format
            End Get
        End Property
        Public Function Read(ByVal buffer As Single(), ByVal offset As Integer, ByVal count As Integer) As Integer Implements ISampleProvider.Read
            Return reader.ReadSamples(buffer, offset, count)
        End Function
        Public Sub Dispose() Implements IDisposable.Dispose
            reader.Dispose()
        End Sub
    End Class
End Class

Public Class PlaybackEvent
    Public Frame As Long
    Public Samples As Single()
End Class

' Interpolate coarse driver reports with a monotonic clock. This clock is only for
' animation; audio onsets remain scheduled by the mixer at exact sample frames.
Public Class PlaybackVisualClock
    Private initialized As Boolean
    Private estimate As Double
    Private lastTimestamp As Double
    Private filteredError As Double
    Private projected As Double
    Private awaitingDevice As Boolean
    Private initialDevice As Double
    Public Sub Reset(ByVal seconds As Double, ByVal timestamp As Double, Optional ByVal awaitDevice As Boolean = False)
        estimate = seconds
        lastTimestamp = timestamp
        projected = seconds
        filteredError = 0
        awaitingDevice = awaitDevice
        initialDevice = seconds
        initialized = True
    End Sub
    Public Sub ResumeAt(ByVal timestamp As Double)
        lastTimestamp = timestamp
    End Sub
    Public Function Update(ByVal deviceSeconds As Double, ByVal timestamp As Double, ByVal playing As Boolean, ByVal submittedSeconds As Double) As Double
        If Not initialized Then Reset(deviceSeconds, timestamp)
        Dim elapsed As Double = Math.Max(0, timestamp - lastTimestamp)
        lastTimestamp = timestamp
        If Not playing Then
            Return Math.Max(estimate, projected)
        End If
        If awaitingDevice AndAlso deviceSeconds > initialDevice Then
            estimate = deviceSeconds
            filteredError = 0
            awaitingDevice = False
            Return estimate
        End If
        Dim predicted As Double = estimate + elapsed
        Dim errorSeconds As Double = deviceSeconds - predicted
        filteredError += (errorSeconds - filteredError) * Math.Min(1, elapsed)
        Dim correction As Double = If(Math.Abs(filteredError) < 0.003, 0, Math.Max(-elapsed * 0.001, Math.Min(elapsed * 0.001, filteredError * elapsed * 0.1)))
        Dim limit As Double = Math.Min(submittedSeconds, deviceSeconds + 0.06)
        estimate = Math.Max(estimate, Math.Min(limit, predicted + correction))
        Return estimate
    End Function
    Public Function Project(ByVal timestamp As Double, ByVal submittedSeconds As Double, ByVal playing As Boolean) As Double
        If Not playing Then Return Math.Max(estimate, projected)
        projected = Math.Max(projected, Math.Min(submittedSeconds, estimate + timestamp - lastTimestamp))
        Return projected
    End Function
End Class

' The output device pulls PCM buffers. Every onset is mixed at its exact sample frame.
Public Class PlaybackMixer
    Implements IWaveProvider, ISampleProvider
    Public Const SampleRate As Integer = 44100
    Private ReadOnly gate As New Object
    Private ReadOnly format As New WaveFormat(SampleRate, 16, 2)
    Private ReadOnly sampleFormat As WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(SampleRate, 2)
    Private events As PlaybackEvent()
    Private eventIndex As Integer
    Private cursor As Long
    Private lastFrame As Long
    Private ReadOnly voices As New List(Of Voice)
    Private work As Single() = {}
    Private pcmWork As Single() = {}
    Public Property Volume As Single = 0.8F
    Private Class Voice
        Public Samples As Single()
        Public Offset As Integer
        Public Delay As Integer
    End Class

    Public Sub New(ByVal sounds As PlaybackEvent(), ByVal startFrame As Long, ByVal endFrame As Long)
        cursor = Math.Max(0, startFrame)
        ReplaceEvents(sounds, endFrame, True)
    End Sub

    Public ReadOnly Property WaveFormat As WaveFormat Implements IWaveProvider.WaveFormat
        Get
            Return format
        End Get
    End Property
    Public ReadOnly Property Frame As Long
        Get
            Return System.Threading.Interlocked.Read(cursor)
        End Get
    End Property

    Private ReadOnly Property FloatWaveFormat As WaveFormat Implements ISampleProvider.WaveFormat
        Get
            Return sampleFormat
        End Get
    End Property

    Public Sub ReplaceEvents(ByVal sounds As PlaybackEvent(), ByVal endFrame As Long, Optional ByVal restoreTails As Boolean = False)
        Dim replacement As PlaybackEvent() = CType(sounds.Clone(), PlaybackEvent())
        Array.Sort(replacement, Function(a, b) a.Frame.CompareTo(b.Frame))
        SyncLock gate
            events = replacement
            lastFrame = endFrame
            eventIndex = 0
            While eventIndex < events.Length AndAlso events(eventIndex).Frame < cursor
                Dim sound As PlaybackEvent = events(eventIndex)
                Dim skip As Long = (cursor - sound.Frame) * 2
                If restoreTails AndAlso skip < sound.Samples.Length Then voices.Add(New Voice With {.Samples = sound.Samples, .Offset = CInt(skip)})
                eventIndex += 1
            End While
        End SyncLock
    End Sub

    Public Function RefreshTimeline(ByVal previous As PlaybackTimeline, ByVal nextTimeline As PlaybackTimeline, ByVal offsetSeconds As Double, ByVal sounds As PlaybackEvent(), ByVal endFrame As Long) As Double
        SyncLock gate
            Dim oldSeconds As Double = cursor / CDbl(SampleRate) + offsetSeconds
            Dim position As Double = previous.PositionAt(oldSeconds)
            Dim stoppedFor As Double = oldSeconds - previous.TimeAt(position)
            Dim newOffset As Double = nextTimeline.TimeAt(position) + stoppedFor - cursor / CDbl(SampleRate)
            Dim shifted As New List(Of PlaybackEvent)
            Dim shift As Long = CLng(Math.Round(newOffset * SampleRate))
            For Each sound As PlaybackEvent In sounds
                shifted.Add(New PlaybackEvent With {.Frame = sound.Frame - shift, .Samples = sound.Samples})
            Next
            ReplaceEvents(shifted.ToArray(), endFrame - shift)
            Return newOffset
        End SyncLock
    End Function

    Public Function Read(ByVal buffer As Byte(), ByVal offset As Integer, ByVal count As Integer) As Integer Implements IWaveProvider.Read
        If buffer Is Nothing Then Throw New ArgumentNullException("buffer")
        If offset < 0 OrElse count < 0 OrElse offset > buffer.Length - count Then Throw New ArgumentOutOfRangeException("count")
        Dim samples As Integer = (count \ 4) * 2
        If pcmWork.Length < samples Then ReDim pcmWork(samples - 1)
        Dim readSamples As Integer = Read(pcmWork, 0, samples)
        ' Compatibility path for PCM callers; playback uses the float path below.
        For i As Integer = 0 To readSamples - 1
            Dim value As Integer = CInt(Math.Round(Math.Max(-1.0, Math.Min(1.0, CDbl(pcmWork(i)))) * 32767))
            buffer(offset + i * 2) = CByte(value And 255)
            buffer(offset + i * 2 + 1) = CByte((value >> 8) And 255)
        Next
        Return readSamples * 2
    End Function

    Public Function Read(ByVal buffer As Single(), ByVal offset As Integer, ByVal count As Integer) As Integer Implements ISampleProvider.Read
        If buffer Is Nothing Then Throw New ArgumentNullException("buffer")
        If offset < 0 OrElse count < 0 OrElse offset > buffer.Length - count Then Throw New ArgumentOutOfRangeException("count")
        SyncLock gate
            Dim frames As Integer = count \ 2
            If frames = 0 Then Return 0
            If cursor >= lastFrame AndAlso voices.Count = 0 AndAlso eventIndex >= events.Length Then Return 0
            If work.Length < frames * 2 Then ReDim work(frames * 2 - 1)
            Array.Clear(work, 0, frames * 2)
            While eventIndex < events.Length AndAlso events(eventIndex).Frame < cursor + frames
                Dim sound As PlaybackEvent = events(eventIndex)
                voices.Add(New Voice With {.Samples = sound.Samples, .Delay = CInt(Math.Max(0, sound.Frame - cursor)) * 2})
                eventIndex += 1
            End While
            For i As Integer = voices.Count - 1 To 0 Step -1
                Dim voice As Voice = voices(i)
                Dim available As Integer = Math.Min(frames * 2 - voice.Delay, voice.Samples.Length - voice.Offset)
                AudioSamples.Add(work, voice.Delay, voice.Samples, voice.Offset, available)
                voice.Offset += available
                voice.Delay = 0
                If voice.Offset >= voice.Samples.Length Then voices.RemoveAt(i)
            Next
            Dim gain As Single = Volume
            For i As Integer = 0 To frames * 2 - 1
                buffer(offset + i) = work(i) * gain
            Next
            System.Threading.Interlocked.Exchange(cursor, cursor + frames)
            Return frames * 2
        End SyncLock
    End Function
End Class

Public Class PlaybackSession
    Implements IDisposable
    Private output As WaveOutEvent
    Public ReadOnly Mixer As PlaybackMixer
    Private ReadOnly rateProvider As PlaybackRateProvider
    Private currentTimeline As PlaybackTimeline
    Private timelineOffset As Double
    Private ReadOnly visualClock As New PlaybackVisualClock
    Private ReadOnly sounds As PlaybackEvent()
    Private ReadOnly startFrame As Long
    Private ReadOnly endFrame As Long
    Public ReadOnly Warnings As String()
    Public PlaybackError As Exception

    Public Sub New(ByVal timeline As PlaybackTimeline, ByVal files As String(), ByVal directory As String, ByVal cache As PlaybackSampleCache, ByVal position As Double)
        currentTimeline = timeline
        startFrame = CLng(Math.Round(timeline.TimeAt(position) * PlaybackMixer.SampleRate))
        Dim sounds As New List(Of PlaybackEvent)
        Dim samples As New Dictionary(Of Integer, Single())
        Dim warnings As New List(Of String)
        Dim missing As New HashSet(Of Integer)
        endFrame = CLng(Math.Ceiling(timeline.EndSeconds * PlaybackMixer.SampleRate))
        For Each note As PlaybackNote In timeline.Notes
            If note.Kind <> 0 OrElse note.SampleId <= 0 OrElse note.SampleId >= files.Length Then Continue For
            Dim data As Single() = Nothing
            If missing.Contains(note.SampleId) Then Continue For
            If Not samples.TryGetValue(note.SampleId, data) Then
                Dim file As String = PlaybackSampleCache.Resolve(directory, files(note.SampleId))
                If file Is Nothing Then
                    warnings.Add("音频缺失：" & If(String.IsNullOrWhiteSpace(files(note.SampleId)), note.SampleId.ToString(), files(note.SampleId)))
                    missing.Add(note.SampleId)
                    Continue For
                End If
                Try
                    data = cache.Load(file)
                Catch ex As Exception
                    Throw New InvalidDataException("音频读取失败：" & Path.GetFileName(file), ex)
                End Try
                samples.Add(note.SampleId, data)
            End If
            Dim frame As Long = CLng(Math.Round(timeline.TimeAt(note.Position) * PlaybackMixer.SampleRate))
            sounds.Add(New PlaybackEvent With {.Frame = frame, .Samples = data})
            endFrame = Math.Max(endFrame, frame + data.Length \ 2)
        Next
        Me.Warnings = warnings.ToArray()
        Me.sounds = sounds.ToArray()
        Mixer = New PlaybackMixer(Me.sounds, startFrame, endFrame)
        rateProvider = New PlaybackRateProvider(Mixer, startFrame)
    End Sub

    Public Property Rate As Double
        Get
            Return rateProvider.Rate
        End Get
        Set(ByVal value As Double)
            rateProvider.Rate = value
        End Set
    End Property

    Public ReadOnly Property Timeline As PlaybackTimeline
        Get
            Return currentTimeline
        End Get
    End Property

    Public Sub Refresh(ByVal prepared As PlaybackSession)
        timelineOffset = Mixer.RefreshTimeline(currentTimeline, prepared.Timeline, timelineOffset, prepared.sounds, prepared.endFrame)
        currentTimeline = prepared.Timeline
    End Sub

    Public Sub Play()
        If output Is Nothing Then
            ' Three 60 ms buffers leave 120 ms queued while the next buffer is
            ' mixed/stretched, tolerating render/GC/DSP spikes on ordinary PCs.
            output = New WaveOutEvent With {.DesiredLatency = 180, .NumberOfBuffers = 3}
            AddHandler output.PlaybackStopped, Sub(sender, e) PlaybackError = e.Exception
            output.Init(New PeakLimitedWaveProvider(rateProvider))
            visualClock.Reset(0, ClockTimestamp(), True)
        Else
            visualClock.ResumeAt(ClockTimestamp())
        End If
        output.Play()
    End Sub
    Public Sub Pause()
        If output IsNot Nothing Then
            Dim position As Double = VisualSeconds
            output.Pause()
            visualClock.ResumeAt(ClockTimestamp())
        End If
    End Sub
    Public ReadOnly Property IsPlaying As Boolean
        Get
            Return output IsNot Nothing AndAlso output.PlaybackState = PlaybackState.Playing
        End Get
    End Property
    Public ReadOnly Property IsPaused As Boolean
        Get
            Return output IsNot Nothing AndAlso output.PlaybackState = PlaybackState.Paused
        End Get
    End Property
    Public ReadOnly Property Seconds As Double
        Get
            If output Is Nothing Then Return startFrame / CDbl(PlaybackMixer.SampleRate)
            Return rateProvider.SourceFrameAt(output.GetPosition() / 4.0) / PlaybackMixer.SampleRate
        End Get
    End Property
    Public ReadOnly Property Position As Double
        Get
            Return Timeline.PositionAt(Seconds + timelineOffset)
        End Get
    End Property
    Private Shared Function ClockTimestamp() As Double
        Return Stopwatch.GetTimestamp() / CDbl(Stopwatch.Frequency)
    End Function
    Public ReadOnly Property VisualSeconds As Double
        Get
            If output Is Nothing Then Return startFrame / CDbl(PlaybackMixer.SampleRate)
            Dim outputSeconds As Double = output.GetPosition() / (4.0 * PlaybackMixer.SampleRate)
            Dim visualOutput As Double = visualClock.Update(outputSeconds, ClockTimestamp(), IsPlaying, rateProvider.RenderedOutputFrames / CDbl(PlaybackMixer.SampleRate))
            Return rateProvider.SourceFrameAt(visualOutput * PlaybackMixer.SampleRate) / PlaybackMixer.SampleRate
        End Get
    End Property
    Public ReadOnly Property VisualPosition As Double
        Get
            Return Timeline.PositionAt(VisualSeconds + timelineOffset)
        End Get
    End Property
    Public Function VisualPositionAt(ByVal presentationTimestamp As Double) As Double
        If output Is Nothing Then Return Timeline.PositionAt(startFrame / CDbl(PlaybackMixer.SampleRate) + timelineOffset)
        Dim ignored As Double = VisualSeconds
        Dim projectedOutput As Double = visualClock.Project(presentationTimestamp, rateProvider.RenderedOutputFrames / CDbl(PlaybackMixer.SampleRate), IsPlaying)
        Return Timeline.PositionAt(rateProvider.SourceFrameAt(projectedOutput * PlaybackMixer.SampleRate) / PlaybackMixer.SampleRate + timelineOffset)
    End Function
    Public Sub Dispose() Implements IDisposable.Dispose
        If output IsNot Nothing Then
            output.Stop()
            output.Dispose()
            output = Nothing
        End If
    End Sub
End Class

Imports System.ComponentModel
Imports NAudio.Wave

Partial Public Class Form1
    Private playback As PlaybackSession
    Private playbackCache As New PlaybackSampleCache
    Private playbackGeneration As Integer
    Private previewGeneration As Integer
    Private previewOutput As WaveOutEvent
    Private playbackLoading As Boolean
    Private playbackPosition As Double = -1
    Private playbackSeekPanel As Integer = -1
    Private playbackVolume As Single = 0.8F
    Private ReadOnly playbackRateSlider As New TrackBar With {.Minimum = 2, .Maximum = 20, .Value = 20, .SmallChange = 1, .LargeChange = 1, .TickFrequency = 2, .AutoSize = False, .Height = 28, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
    Private ReadOnly playbackRateLabel As New Label With {.AutoSize = True, .TextAlign = ContentAlignment.MiddleRight, .Dock = DockStyle.Fill, .Text = "1.00×"}
    Private ReadOnly playbackTimer As New System.Windows.Forms.Timer With {.Interval = 16}
    Private playbackTimerPrecision As Boolean
    Private playbackFrames As PlaybackFramePump
    Private playbackFrameTimestamp As Double
    Private playbackFrameRenderMilliseconds As Double
    Private updatingPlaybackViewport As Boolean
    Private ReadOnly playbackViewports As Double() = {Double.NaN, Double.NaN, Double.NaN}
    Private lastScrollbarSync As Long
    Private ReadOnly pauseButton As New ToolStripButton("暂停")
    Private ReadOnly pauseMenu As New ToolStripMenuItem("暂停") With {.ShortcutKeys = Keys.F4}
    Private ReadOnly followButton As New ToolStripButton("跟随") With {.CheckOnClick = True, .Checked = True}
    Private ReadOnly playbackStatus As New ToolStripLabel
    Private playbackWarnings As String() = {}
    Private playbackSignature As Long
    Private playbackRefreshing As Boolean
    Private lastPlaybackRefresh As DateTime

    Private Sub InitializePlayback() Handles Me.Shown
        TBMain.Items.Insert(TBMain.Items.IndexOf(TBStop), pauseButton)
        TBMain.Items.Insert(TBMain.Items.IndexOf(TBPOptions), followButton)
        TBMain.Items.Insert(TBMain.Items.IndexOf(TBPOptions), hitEffectsButton)
        TBMain.Items.Insert(TBMain.Items.IndexOf(TBPOptions) + 1, playbackStatus)
        mnPreview.DropDownItems.Insert(2, pauseMenu)
        AddHandler pauseButton.Click, AddressOf TogglePlaybackPause
        AddHandler pauseMenu.Click, AddressOf TogglePlaybackPause
        AddHandler playbackTimer.Tick, AddressOf PlaybackMaintenanceTick
        AddHandler playbackStatus.Click, AddressOf ShowPlaybackWarnings
        AddHandler hitEffectsButton.CheckedChanged, AddressOf HitEffectsChanged
        AddHandler followButton.CheckedChanged,
            Sub(sender, e)
                ClearPlaybackViewports()
                PausedPlaybackViewportChanged(spFocus)
                HitEffectsChanged(sender, e)
            End Sub
        If DispLang = "" AndAlso IO.File.Exists(My.Application.Info.DirectoryPath & "\Data\chs.Lang.xml") Then LoadLocale(My.Application.Info.DirectoryPath & "\Data\chs.Lang.xml")
        ApplyPlaybackLabels()
        InitializePlaybackRateControls()
        InitializeToolbarWrapping()
    End Sub

    Private Sub InitializePlaybackRateControls()
        If playbackRateSlider.Parent IsNot Nothing Then Return
        Dim row As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 3, .RowCount = 1, .Dock = DockStyle.Fill, .Margin = New Padding(0)}
        row.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        row.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        row.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        row.RowStyles.Add(New RowStyle(SizeType.Absolute, 28))
        row.Controls.Add(New Label With {.Text = "倍速", .AutoSize = True, .Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleLeft}, 0, 0)
        row.Controls.Add(playbackRateSlider, 1, 0)
        row.Controls.Add(playbackRateLabel, 2, 0)
        POGridPart1.SuspendLayout()
        POGridPart1.RowCount = 5
        POGridPart1.RowStyles(4).SizeType = SizeType.AutoSize
        POGridPart1.SetRow(CGDisableVertical, 4)
        POGridPart1.SetRow(CGSnap, 3)
        POGridPart1.Controls.Add(row, 0, 2)
        POGridPart1.ResumeLayout(True)
        AddHandler playbackRateSlider.ValueChanged, AddressOf PlaybackRateChanged
        PlaybackRateChanged(Me, EventArgs.Empty)
    End Sub

    Private Sub PlaybackRateChanged(ByVal sender As Object, ByVal e As EventArgs)
        Dim rate As Double = playbackRateSlider.Value / 20.0
        playbackRateLabel.Text = rate.ToString("0.00", Globalization.CultureInfo.InvariantCulture) & "×"
        If playback IsNot Nothing Then playback.Rate = rate
    End Sub

    Private Sub ApplyPlaybackLabels()
        TBPlayB.Text = "从头播放"
        TBPlayB.ToolTipText = "从头播放 (F5)"
        TBPlay.Text = "当前位置"
        TBPlay.ToolTipText = "当前位置 (F6)"
        TBStop.Text = "停止"
        TBStop.ToolTipText = "停止 (F7)"
        mnPlayB.Text = "从头播放"
        mnPlay.Text = "当前位置"
        mnStop.Text = "停止"
        TBPOptions.Text = "播放设置"
        mnPOptions.Text = "播放设置"
        mnImportIBMSC.Text = "导入工程"
        TBImportIBMSC.Text = "导入工程"
        mnExport.Text = "导出工程"
        TBExport.Text = "导出工程"
        pauseButton.ToolTipText = "暂停 / 继续 (空格 / F4)"
        TBPlay.ToolTipText = "当前位置 (空格 / F6)"
        followButton.ToolTipText = "谱面跟随"
    End Sub

    Private Function CapturePlaybackTimeline() As PlaybackTimeline
        SortByVPositionInsertion()
        UpdatePairing()
        Dim notes As New List(Of PlaybackNote)
        Dim lastPosition As Double = 0
        For i As Integer = 1 To UBound(K)
            Dim note As Note = K(i)
            lastPosition = Math.Max(lastPosition, note.VPosition + note.Length)
            If note.ColumnIndex = niBPM OrElse note.ColumnIndex = niSTOP Then
                notes.Add(New PlaybackNote With {.Position = note.VPosition, .Kind = note.ColumnIndex, .Value = note.Value / 10000.0})
                Continue For
            End If
            ' Visibility is an editor preference; hidden keys and LN tails are not autoplay sounds.
            If note.Hidden Then Continue For
            If Not ((note.ColumnIndex >= niA1 AndAlso note.ColumnIndex <= niA8) OrElse
                    (note.ColumnIndex >= niD1 AndAlso note.ColumnIndex <= niD8) OrElse note.ColumnIndex >= niB) Then Continue For
            If LnObj > 0 AndAlso note.Value \ 10000 = LnObj AndAlso note.ColumnIndex < niB Then Continue For
            If Not NTInput AndAlso note.LongNote AndAlso note.PairWithI > 0 AndAlso K(note.PairWithI).VPosition < note.VPosition Then Continue For
            notes.Add(New PlaybackNote With {.Position = note.VPosition, .SampleId = note.Value \ 10000, .ColumnIndex = note.ColumnIndex})
        Next
        Return New PlaybackTimeline(notes.ToArray(), K(0).Value / 10000.0, lastPosition)
    End Function

    Private Function PlaybackDirectory() As String
        Dim directory As String = ExcludeFileName(FileName)
        If directory = "" Then directory = InitPath
        If directory = "" Then directory = My.Application.Info.DirectoryPath
        Return Path.GetFullPath(directory)
    End Function

    Private Sub StartPlayback(ByVal fromBeginning As Boolean)
        StartPlaybackAt(If(fromBeginning, 0.0, JudgmentPosition(spFocus)))
    End Sub

    Private Sub StartPlaybackAt(ByVal position As Double)
        position = Math.Max(0, position)
        StopPlayback()
        StopSamplePreview()
        Dim timeline As PlaybackTimeline
        Try
            timeline = CapturePlaybackTimeline()
        Catch ex As Exception
            MessageBox.Show(Me, ex.Message, "播放失败", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End Try
        Dim files As String() = CType(hWAV.Clone(), String())
        Dim directory As String = PlaybackDirectory()
        Dim cache As PlaybackSampleCache = playbackCache
        Dim generation As Integer = playbackGeneration
        playbackSignature = CapturePlaybackSignature()
        Dim worker As New BackgroundWorker
        playbackLoading = True
        playbackStatus.Text = "加载中"
        AddHandler worker.DoWork, Sub(sender, e) e.Result = New PlaybackSession(timeline, files, directory, cache, position)
        AddHandler worker.RunWorkerCompleted,
            Sub(sender, e)
                worker.Dispose()
                If generation <> playbackGeneration OrElse IsDisposed Then
                    If e.Error Is Nothing AndAlso e.Result IsNot Nothing Then DirectCast(e.Result, PlaybackSession).Dispose()
                    Return
                End If
                playbackLoading = False
                If e.Error IsNot Nothing Then
                    playbackStatus.Text = "播放失败"
                    MessageBox.Show(Me, e.Error.Message, "播放失败", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                    Return
                End If
                playback = DirectCast(e.Result, PlaybackSession)
                playback.Mixer.Volume = playbackVolume
                playback.Rate = playbackRateSlider.Value / 20.0
                playbackWarnings = playback.Warnings
                playbackStatus.ToolTipText = String.Join(vbCrLf, playbackWarnings)
                Try
                    playbackPosition = position
                    ApplyPlaybackFollow()
                    SyncPlaybackScrollbars(True)
                    ResetPlaybackHitEffects(True)
                    PreparePlaybackScenes()
                    playback.Play()
                    InvalidatePanels(True)
                    SetPlaybackAnimation(True)
                    playbackTimer.Start()
                    UpdatePlaybackControls()
                Catch ex As Exception
                    StopPlayback()
                    MessageBox.Show(Me, "音频设备不可用", "播放失败", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End Try
            End Sub
        worker.RunWorkerAsync()
    End Sub

    Private Sub TogglePlaybackPause(ByVal sender As Object, ByVal e As EventArgs)
        If playback Is Nothing Then Return
        If playback.IsPaused AndAlso playbackSeekPanel >= 0 Then
            spFocus = playbackSeekPanel
            Dim position As Double = JudgmentPosition(spFocus)
            StartPlaybackAt(position)
            Return
        End If
        If playback.IsPaused Then playback.Play() Else playback.Pause()
        playbackSeekPanel = -1
        playbackPosition = playback.VisualPosition
        hitEffects.Seek(playbackPosition)
        hitEffectsWereActive = False
        ApplyPlaybackFollow()
        SyncPlaybackScrollbars(True)
        InvalidatePanels(True)
        SetPlaybackAnimation(playback.IsPlaying)
        UpdatePlaybackControls()
    End Sub

    Private Sub UpdatePlaybackControls()
        Dim paused As Boolean = playback IsNot Nothing AndAlso playback.IsPaused
        pauseButton.Text = If(paused, "继续", "暂停")
        pauseMenu.Text = pauseButton.Text
        pauseButton.Enabled = playback IsNot Nothing
        pauseMenu.Enabled = pauseButton.Enabled
        playbackStatus.Text = If(playbackWarnings.Length > 0, "缺音：" & playbackWarnings.Length.ToString(), "")
    End Sub

    Private Sub StopPlayback(Optional ByVal resetCache As Boolean = False)
        playbackSeekPanel = -1
        playbackGeneration += 1
        playbackRefreshing = False
        playbackLoading = False
        playbackTimer.Stop()
        SetPlaybackAnimation(False)
        SyncPlaybackScrollbars(True)
        ClearPlaybackViewports()
        If playback IsNot Nothing Then
            playback.Dispose()
            playback = Nothing
        End If
        ClearPlaybackScenes()
        hitEffects.Reset(New PlaybackNote() {}, 0)
        hitEffectsWereActive = False
        ClearHitEffectSprites()
        playbackPosition = -1
        playbackStatus.Text = ""
        playbackStatus.ToolTipText = ""
        playbackWarnings = New String() {}
        If resetCache Then playbackCache = New PlaybackSampleCache
        UpdatePlaybackControls()
        If Not IsInitializing AndAlso spMain IsNot Nothing Then RefreshPanelAll()
    End Sub

    Private Sub PlaybackTick(ByVal sender As Object, ByVal e As EventArgs)
        PlaybackTickAt(Stopwatch.GetTimestamp() / CDbl(Stopwatch.Frequency))
    End Sub

    Private Sub PlaybackTickAt(ByVal presentationTimestamp As Double)
        If playback Is Nothing Then Return
        If Not playback.IsPlaying AndAlso Not playback.IsPaused Then
            Dim failed As Boolean = playback.PlaybackError IsNot Nothing
            StopPlayback()
            If failed Then MessageBox.Show(Me, "音频设备已断开", "播放失败", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            Return
        End If
        Dim previousPosition As Double = playbackPosition
        playbackFrameTimestamp = presentationTimestamp
        playbackPosition = playback.VisualPositionAt(presentationTimestamp)
        Dim previousEffects As Boolean = hitEffectsWereActive
        If playback.IsPlaying Then hitEffects.Advance(playbackPosition, presentationTimestamp)
        hitEffectsWereActive = hitEffectsButton.Checked AndAlso followButton.Checked AndAlso playback.IsPlaying AndAlso hitEffects.HasActive(presentationTimestamp)
        If followButton.Checked AndAlso playback.IsPlaying Then
            ApplyPlaybackFollow()
        End If
        If playbackPosition <> previousPosition OrElse previousEffects OrElse hitEffectsWereActive Then
            Dim renderingStarted As Long = Stopwatch.GetTimestamp()
            InvalidatePanels(True)
            For Each panel As Panel In spMain
                If panel.Visible AndAlso Not panel.IsDisposed Then panel.Update()
            Next
            playbackFrameRenderMilliseconds = (Stopwatch.GetTimestamp() - renderingStarted) * 1000.0 / Stopwatch.Frequency
        End If
    End Sub

    <DllImport("winmm.dll")>
    Private Shared Function timeBeginPeriod(ByVal period As UInteger) As UInteger
    End Function
    <DllImport("winmm.dll")>
    Private Shared Function timeEndPeriod(ByVal period As UInteger) As UInteger
    End Function

    Private Sub SetPlaybackAnimation(ByVal active As Boolean)
        If active AndAlso Not playbackTimerPrecision Then playbackTimerPrecision = timeBeginPeriod(1) = 0
        If active AndAlso playbackFrames Is Nothing Then
            Try
                playbackFrames = New PlaybackFramePump(Me, Sub(timestamp As Double) PlaybackTickAt(timestamp))
            Catch ex As System.ComponentModel.Win32Exception
                playbackFrames = Nothing
            End Try
        End If
        If Not active AndAlso playbackFrames IsNot Nothing Then
            playbackFrames.Dispose()
            playbackFrames = Nothing
        End If
        If Not active AndAlso playbackTimerPrecision Then
            timeEndPeriod(1)
            playbackTimerPrecision = False
        End If
        playbackTimer.Interval = If(active AndAlso playbackFrames Is Nothing, 16, 250)
    End Sub

    Private Sub PlaybackMaintenanceTick(ByVal sender As Object, ByVal e As EventArgs)
        If playbackFrames IsNot Nothing AndAlso Not playbackFrames.IsRunning Then
            playbackFrames.Dispose()
            playbackFrames = Nothing
            playbackTimer.Interval = 16
        End If
        If playbackFrames Is Nothing Then PlaybackTick(sender, e)
        If playback IsNot Nothing AndAlso DateTime.UtcNow - lastPlaybackRefresh > TimeSpan.FromMilliseconds(250) Then
            lastPlaybackRefresh = DateTime.UtcNow
            RefreshPlaybackContent()
        End If
    End Sub

    Private Sub PlaybackDisplayChanged(ByVal sender As Object, ByVal e As EventArgs) Handles Me.LocationChanged
        If playback Is Nothing OrElse Not playback.IsPlaying OrElse playbackFrames Is Nothing Then Return
        If Screen.FromControl(Me).DeviceName = playbackFrames.DisplayDevice Then Return
        playbackFrames.Dispose()
        playbackFrames = Nothing
        SetPlaybackAnimation(True)
    End Sub

    Private Sub ClearPlaybackViewports()
        For i As Integer = 0 To playbackViewports.Length - 1
            playbackViewports(i) = Double.NaN
        Next
    End Sub

    Private Function ViewportScroll(ByVal index As Integer) As Double
        If playback IsNot Nothing AndAlso followButton.Checked AndAlso Not Double.IsNaN(playbackViewports(index)) Then Return playbackViewports(index)
        Return spV(index)
    End Function

    Private Shared Function JudgmentLineY(ByVal height As Integer) As Double
        Return Math.Max(0, height * 0.78 - 1)
    End Function

    Private Function JudgmentPosition(ByVal index As Integer) As Double
        Dim height As Integer = spMain(index).Height
        Return Math.Max(0, (height - 1 - JudgmentLineY(height)) / gxHeight - ViewportScroll(index))
    End Function

    Private Sub PausedPlaybackViewportChanged(ByVal index As Integer)
        If playback Is Nothing OrElse Not playback.IsPaused OrElse updatingPlaybackViewport Then Return
        If spMain Is Nothing OrElse index < 0 OrElse index >= spMain.Length OrElse Not spMain(index).Visible Then Return
        ' Resolve height, zoom and fractional scroll when resuming. Linked scrollbar
        ' events finish with the pane in which the user originally scrolled.
        playbackSeekPanel = index
    End Sub

    Private Sub ApplyPlaybackFollow()
        If Not followButton.Checked Then Return
        Dim margin As Double = spMain(spFocus).Height * 0.22 / gxHeight
        UpdatePlaybackViewport(spFocus, margin - playbackPosition)
    End Sub

    Private Sub UpdatePlaybackViewport(ByVal index As Integer, ByVal scroll As Double)
        Dim offsets As Integer() = CType(spDiff.Clone(), Integer())
        updatingPlaybackViewport = True
        Try
            SetPlaybackViewport(index, scroll)
            Dim nextIndex As Integer = (index + 1) Mod 3
            Dim previousIndex As Integer = (index + 2) Mod 3
            If spLock(nextIndex) Then SetPlaybackViewport(nextIndex, scroll + offsets(index))
            If spLock(previousIndex) Then SetPlaybackViewport(previousIndex, scroll - offsets(previousIndex))
        Finally
            updatingPlaybackViewport = False
        End Try
        SyncPlaybackScrollbars()
    End Sub

    Private Sub SetPlaybackViewport(ByVal index As Integer, ByVal scroll As Double)
        Dim bar As VScrollBar = If(index = 0, VSL, If(index = 2, VSR, VS))
        scroll = Math.Max(bar.Minimum, scroll)
        playbackViewports(index) = scroll
    End Sub

    Private Sub SyncPlaybackScrollbars(Optional ByVal force As Boolean = False)
        Dim now As Long = Stopwatch.GetTimestamp()
        If Not force AndAlso now - lastScrollbarSync < Stopwatch.Frequency * 0.12 Then Return
        lastScrollbarSync = now
        Dim previous As Boolean = updatingPlaybackViewport
        updatingPlaybackViewport = True
        Try
            For i As Integer = 0 To playbackViewports.Length - 1
                If Double.IsNaN(playbackViewports(i)) Then Continue For
                Dim bar As VScrollBar = If(i = 0, VSL, If(i = 2, VSR, VS))
                Dim value As Integer = CInt(Math.Round(playbackViewports(i), MidpointRounding.AwayFromZero))
                value = Math.Max(bar.Minimum, Math.Min(0, value))
                If bar.Value <> value Then bar.Value = value
            Next
        Finally
            updatingPlaybackViewport = previous
        End Try
    End Sub

    Private Function CapturePlaybackSignature() As Long
        Dim first As Long = 2166136261L
        Dim second As Long = 5381
        MixPlaybackSignature(first, second, K(0).Value)
        MixPlaybackSignature(first, second, CInt(NTInput))
        MixPlaybackSignature(first, second, LnObj)
        For i As Integer = 1 To UBound(K)
            With K(i)
                MixPlaybackSignature(first, second, .VPosition.GetHashCode())
                MixPlaybackSignature(first, second, .ColumnIndex)
                MixPlaybackSignature(first, second, .Value)
                MixPlaybackSignature(first, second, .Length.GetHashCode())
                MixPlaybackSignature(first, second, CInt(.LongNote))
                MixPlaybackSignature(first, second, CInt(.Hidden))
            End With
        Next
        For Each file As String In hWAV
            If file IsNot Nothing Then
                For Each character As Char In file
                    MixPlaybackSignature(first, second, AscW(character))
                Next
            End If
            MixPlaybackSignature(first, second, 0)
        Next
        Return (first << 32) Or second
    End Function

    Private Sub MixPlaybackSignature(ByRef first As Long, ByRef second As Long, ByVal value As Integer)
        first = ((first * 31) Xor CLng(value)) And &HFFFFFFFFL
        second = ((second * 33) + CLng(value)) And &HFFFFFFFFL
    End Sub

    Private Sub RefreshPlaybackContent()
        If playback Is Nothing OrElse playbackRefreshing Then Return
        Dim signature As Long = CapturePlaybackSignature()
        If signature = playbackSignature Then Return
        Dim timeline As PlaybackTimeline
        Try
            timeline = CapturePlaybackTimeline()
        Catch ex As Exception
            playbackSignature = signature
            playbackStatus.Text = "BPM 无效"
            Return
        End Try
        Dim generation As Integer = playbackGeneration
        Dim directory As String = PlaybackDirectory()
        Dim files As String() = CType(hWAV.Clone(), String())
        Dim cache As PlaybackSampleCache = playbackCache
        Dim worker As New BackgroundWorker
        playbackRefreshing = True
        playbackSignature = signature
        AddHandler worker.DoWork, Sub(sender, e) e.Result = New PlaybackSession(timeline, files, directory, cache, 0)
        AddHandler worker.RunWorkerCompleted,
            Sub(sender, e)
                worker.Dispose()
                If generation <> playbackGeneration OrElse playback Is Nothing OrElse IsDisposed Then Return
                playbackRefreshing = False
                If e.Error IsNot Nothing Then
                    playbackStatus.Text = "更新失败"
                    playbackStatus.ToolTipText = e.Error.Message
                    Return
                End If
                Using prepared As PlaybackSession = DirectCast(e.Result, PlaybackSession)
                    playback.Refresh(prepared)
                    playbackPosition = playback.VisualPosition
                    ResetPlaybackHitEffects(False)
                    InvalidatePanels(True)
                    playbackWarnings = prepared.Warnings
                    playbackStatus.ToolTipText = String.Join(vbCrLf, playbackWarnings)
                    UpdatePlaybackControls()
                End Using
            End Sub
        worker.RunWorkerAsync()
    End Sub

    Private Sub DrawPlaybackLine(ByVal graphics As Graphics, ByVal scroll As Double, ByVal height As Integer, ByVal width As Integer)
        Dim y As Single = CSng(JudgmentLineY(height))
        Using pen As New Pen(Color.FromArgb(255, 90, 230, 180), 2)
            graphics.DrawLine(pen, 0.0F, y, CSng(width), y)
        End Using
        DrawJudgmentCombo(graphics, scroll, height, width)
    End Sub

    Private Sub ShowPlaybackWarnings(ByVal sender As Object, ByVal e As EventArgs)
        If playbackWarnings.Length = 0 Then Return
        MessageBox.Show(Me, String.Join(vbCrLf, playbackWarnings), "音频缺失", MessageBoxButtons.OK, MessageBoxIcon.Warning)
    End Sub

    Private Sub ShowPlaybackOptions()
        Using dialog As New Form With {.Text = "播放设置", .FormBorderStyle = FormBorderStyle.FixedDialog,
                                      .StartPosition = FormStartPosition.CenterParent, .ClientSize = New Size(280, 140),
                                      .MaximizeBox = False, .MinimizeBox = False}
            Dim label As New Label With {.Text = "音量", .Location = New Point(16, 18), .AutoSize = True}
            Dim volume As New TrackBar With {.Minimum = 0, .Maximum = 100, .Value = CInt(playbackVolume * 100),
                                            .TickFrequency = 10, .Location = New Point(60, 12), .Size = New Size(200, 45)}
            Dim follow As New CheckBox With {.Text = "谱面跟随", .Checked = followButton.Checked, .Location = New Point(20, 64), .AutoSize = True}
            Dim ok As New Button With {.Text = "确定", .DialogResult = DialogResult.OK, .Location = New Point(184, 100), .Size = New Size(75, 25)}
            AddHandler volume.ValueChanged,
                Sub(sender, e)
                    playbackVolume = volume.Value / 100.0F
                    If playback IsNot Nothing Then playback.Mixer.Volume = playbackVolume
                End Sub
            dialog.Controls.AddRange(New Control() {label, volume, follow, ok})
            dialog.AcceptButton = ok
            dialog.ShowDialog(Me)
            followButton.Checked = follow.Checked
        End Using
    End Sub

    Private Sub StopSamplePreview()
        previewGeneration += 1
        If previewOutput IsNot Nothing Then
            previewOutput.Stop()
            previewOutput.Dispose()
            previewOutput = Nothing
        End If
    End Sub

    Private Sub StartSamplePreview(ByVal file As String)
        StopSamplePreview()
        ' Keep editing clicks from adding a second copy of a keysound over chart playback.
        If playback IsNot Nothing OrElse playbackLoading Then Return
        Dim generation As Integer = previewGeneration
        Dim cache As PlaybackSampleCache = playbackCache
        Dim worker As New BackgroundWorker
        AddHandler worker.DoWork,
            Sub(sender, e)
                Dim resolved As String = PlaybackSampleCache.Resolve(Path.GetDirectoryName(file), Path.GetFileName(file))
                If resolved IsNot Nothing Then e.Result = cache.Load(resolved)
            End Sub
        AddHandler worker.RunWorkerCompleted,
            Sub(sender, e)
                worker.Dispose()
                If generation <> previewGeneration OrElse IsDisposed Then Return
                If e.Error IsNot Nothing OrElse e.Result Is Nothing Then Return
                Dim data As Single() = DirectCast(e.Result, Single())
                Dim mixer As New PlaybackMixer(New PlaybackEvent() {New PlaybackEvent With {.Samples = data}}, 0, data.Length \ 2)
                mixer.Volume = playbackVolume
                Try
                    previewOutput = New WaveOutEvent With {.DesiredLatency = 180, .NumberOfBuffers = 3}
                    previewOutput.Init(mixer)
                    previewOutput.Play()
                Catch ex As Exception
                    StopSamplePreview()
                End Try
            End Sub
        worker.RunWorkerAsync()
    End Sub
End Class

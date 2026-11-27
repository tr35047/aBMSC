Partial Public Class Form1
    Private ReadOnly hitEffectsButton As New ToolStripButton("打击特效") With {
        .CheckOnClick = True, .Checked = True, .ToolTipText = "打击特效"
    }
    Private ReadOnly hitEffects As New PlaybackHitEffects
    Private hitEffectsWereActive As Boolean
    Private Const HitEffectFrames As Integer = 6
    Private Const HitEffectSourceSize As Integer = 96
    Private hitEffectTexture As Bitmap
    Private ReadOnly hitEffectSprites As New Dictionary(Of Integer, HitEffectSprite)

    Private NotInheritable Class HitEffectSprite
        Implements IDisposable
        Public Width As Integer
        Public Frames As Bitmap()
        Public Sub Dispose() Implements IDisposable.Dispose
            For Each frame As Bitmap In Frames
                frame.Dispose()
            Next
        End Sub
    End Class

    Private Sub HitEffectsChanged(ByVal sender As Object, ByVal e As EventArgs)
        hitEffects.Seek(Math.Max(0, playbackPosition))
        hitEffectsWereActive = False
        If hitEffectsButton.Checked Then
            WarmHitEffectSprites()
        Else
            ClearHitEffectSprites()
        End If
        InvalidatePanels(True)
    End Sub

    Private Sub ResetPlaybackHitEffects(ByVal includeStart As Boolean)
        hitEffects.Reset(playback.Timeline.Notes, Math.Max(0, playbackPosition), includeStart)
        hitEffectsWereActive = False
        WarmHitEffectSprites()
    End Sub

    Private Sub ClearHitEffectSprites()
        For Each sprite As HitEffectSprite In hitEffectSprites.Values
            sprite.Dispose()
        Next
        hitEffectSprites.Clear()
        If hitEffectTexture IsNot Nothing Then hitEffectTexture.Dispose()
        hitEffectTexture = Nothing
    End Sub

    Private Sub WarmHitEffectSprites()
        If Not hitEffectsButton.Checked OrElse playback Is Nothing OrElse spMain Is Nothing Then Return
        Dim columns As New HashSet(Of Integer)
        For Each note As PlaybackNote In playback.Timeline.Notes
            Dim column As Integer = note.ColumnIndex
            If note.Kind <> 0 OrElse column < 4 OrElse column > gCol OrElse column >= PlaybackHitEffects.MaxColumns OrElse nLength(column) <= 0 Then Continue For
            If Not columns.Add(column) Then Continue For
            For panel As Integer = 0 To spMain.Length - 1
                If Not spMain(panel).Visible Then Continue For
                Dim left As Single = (nLeft(column) - spH(panel)) * gxWidth
                If left < spMain(panel).Width AndAlso left + nLength(column) * gxWidth > 0 Then
                    EnsureHitEffectSprite(column)
                    Exit For
                End If
            Next
        Next
    End Sub

    Private Function EnsureHitEffectSprite(ByVal column As Integer) As HitEffectSprite
        Dim width As Integer = Math.Max(96, Math.Min(160, CInt(Math.Ceiling(nLength(column) * gxWidth * 2))))
        Dim sprite As HitEffectSprite = Nothing
        If hitEffectSprites.TryGetValue(column, sprite) Then
            If sprite.Width = width Then Return sprite
            sprite.Dispose()
            hitEffectSprites.Remove(column)
        End If
        EnsureHitEffectTexture()
        sprite = New HitEffectSprite With {.Width = width, .Frames = New Bitmap(HitEffectFrames - 1) {}}
        For frame As Integer = 0 To HitEffectFrames - 1
            Dim bitmap As New Bitmap(width, width, Imaging.PixelFormat.Format32bppPArgb)
            Using canvas As Graphics = Graphics.FromImage(bitmap)
                canvas.InterpolationMode = Drawing2D.InterpolationMode.HighQualityBilinear
                canvas.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half
                canvas.DrawImage(hitEffectTexture, New Rectangle(0, 0, width, width), New Rectangle(frame * HitEffectSourceSize, 0, HitEffectSourceSize, HitEffectSourceSize), GraphicsUnit.Pixel)
            End Using
            sprite.Frames(frame) = bitmap
        Next
        hitEffectSprites.Add(column, sprite)
        Return sprite
    End Function

    Private Sub EnsureHitEffectTexture()
        If hitEffectTexture IsNot Nothing Then Return
        ' The middle row contains six 96x96 frames, inside a one-pixel border.
        ' Embed the original skin so portable builds never depend on a loose file.
        Using stream As Stream = GetType(Form1).Assembly.GetManifestResourceStream("iBMSC.HitEffects.skin_03.png")
            Using skin As New Bitmap(stream), transparency As New Imaging.ImageAttributes
                transparency.SetColorKey(Color.Black, Color.Black)
                Dim texture As New Bitmap(HitEffectFrames * HitEffectSourceSize, HitEffectSourceSize, Imaging.PixelFormat.Format32bppPArgb)
                Using canvas As Graphics = Graphics.FromImage(texture)
                    canvas.InterpolationMode = Drawing2D.InterpolationMode.NearestNeighbor
                    canvas.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half
                    canvas.DrawImage(skin, New Rectangle(0, 0, texture.Width, texture.Height), 1, 66, texture.Width, texture.Height, GraphicsUnit.Pixel, transparency)
                End Using
                hitEffectTexture = texture
            End Using
        End Using
    End Sub

    Private Sub DrawPlaybackHitEffects(ByVal canvas As Graphics, ByVal panel As Integer, ByVal height As Integer, ByVal width As Integer)
        If Not hitEffectsButton.Checked OrElse playback Is Nothing OrElse Not playback.IsPlaying OrElse Not followButton.Checked Then Return
        If Math.Abs(JudgmentPosition(panel) - playbackPosition) * gxHeight > 1 Then Return
        Dim timestamp As Double = playbackFrameTimestamp
        If Not hitEffects.HasActive(timestamp) Then Return
        For column As Integer = 4 To Math.Min(gCol, PlaybackHitEffects.MaxColumns - 1)
            Dim progress As Double = hitEffects.Progress(column, timestamp)
            If progress < 0 OrElse nLength(column) <= 0 Then Continue For
            Dim left As Single = (nLeft(column) - spH(panel)) * gxWidth
            If left >= width OrElse left + nLength(column) * gxWidth <= 0 Then Continue For
            Dim sprite As HitEffectSprite = EnsureHitEffectSprite(column)
            Dim frame As Integer = Math.Min(HitEffectFrames - 1, CInt(Math.Floor(progress * HitEffectFrames)))
            Dim x As Integer = CInt(Math.Floor(left + (nLength(column) * gxWidth - sprite.Width) / 2))
            canvas.DrawImageUnscaled(sprite.Frames(frame), x, CInt(Math.Floor(JudgmentLineY(height) - sprite.Width / 2.0)))
        Next
    End Sub
End Class

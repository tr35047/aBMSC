Option Strict On

Partial Public Class Form1
    Private Class ScrollScene
        Public Image As Bitmap
        Public Surface As PlaybackSceneSurface
        Public OriginPixels As Double
        Public Margin As Integer
        Public ViewHeight As Integer
        Public Width As Integer
        Public HorizontalScroll As Integer
        Public ScaleX As Single
        Public ScaleY As Single
        Public Dirty As Boolean = True
    End Class
    Private ReadOnly scrollScenes As ScrollScene() = {Nothing, Nothing, Nothing}
    Private transientPaintInvalidation As Boolean
    Private lastPlaybackSceneNative As Boolean
    Private lastPlaybackSceneMilliseconds As Double

    Private Sub InvalidatePlaybackScene(ByVal index As Integer)
        If scrollScenes(index) IsNot Nothing Then scrollScenes(index).Dirty = True
    End Sub

    Private Sub InvalidatePlaybackScenes()
        For i As Integer = 0 To scrollScenes.Length - 1
            InvalidatePlaybackScene(i)
        Next
    End Sub

    Private Sub ClearPlaybackScenes()
        For i As Integer = 0 To scrollScenes.Length - 1
            If scrollScenes(i) IsNot Nothing Then
                If scrollScenes(i).Surface IsNot Nothing Then
                    scrollScenes(i).Surface.Dispose()
                ElseIf scrollScenes(i).Image IsNot Nothing Then
                    scrollScenes(i).Image.Dispose()
                End If
            End If
            scrollScenes(i) = Nothing
        Next
    End Sub

    Private Function CanCachePlaybackScene() As Boolean
        Return playback IsNot Nothing AndAlso followButton.Checked AndAlso
               Not MiddleButtonClicked AndAlso DDFileName.Length = 0 AndAlso
               pMouseDown = New Point(-1, -1) AndAlso
               Not (TempDraw AndAlso TempColumn >= 0)
    End Function

    Private Sub PreparePlaybackScenes()
        If Not CanCachePlaybackScene() Then Return
        For i As Integer = 0 To spMain.Length - 1
            If spMain(i).Visible AndAlso spMain(i).Width > 0 AndAlso spMain(i).Height > 0 Then
                Dim scene As ScrollScene = EnsurePlaybackScene(i)
            End If
        Next
    End Sub

    Private Function EnsurePlaybackScene(ByVal index As Integer) As ScrollScene
        Dim width As Integer = spMain(index).Width
        Dim height As Integer = spMain(index).Height
        Dim pixels As Double = -ViewportScroll(index) * gxHeight
        Dim scene As ScrollScene = scrollScenes(index)
        If scene Is Nothing Then
            scene = New ScrollScene
            scrollScenes(index) = scene
        End If
        Dim margin As Integer = Math.Min(384, Math.Max(96, height \ 3))
        Dim imageHeight As Integer = height + margin * 2
        If scene.Width <> width OrElse scene.ViewHeight <> height OrElse scene.Image Is Nothing Then
            If scene.Surface IsNot Nothing Then
                scene.Surface.Dispose()
            ElseIf scene.Image IsNot Nothing Then
                scene.Image.Dispose()
            End If
            scene.Surface = Nothing
            Try
                scene.Surface = New PlaybackSceneSurface(width, imageHeight)
                scene.Image = scene.Surface.Image
            Catch ex As InvalidOperationException
                scene.Image = New Bitmap(width, imageHeight, Imaging.PixelFormat.Format32bppPArgb)
            End Try
            scene.Dirty = True
        End If
        If scene.Dirty OrElse scene.Width <> width OrElse scene.ViewHeight <> height OrElse
           scene.HorizontalScroll <> spH(index) OrElse scene.ScaleX <> gxWidth OrElse scene.ScaleY <> gxHeight Then
            Dim origin As Double = Math.Floor(pixels) - margin
            Using graphics As Graphics = Graphics.FromImage(scene.Image)
                RenderChartPanel(index, New Rectangle(0, 0, width, imageHeight), graphics, imageHeight, -origin / gxHeight, False)
            End Using
            scene.OriginPixels = origin
            scene.Width = width
            scene.ViewHeight = height
            scene.Margin = margin
            scene.HorizontalScroll = spH(index)
            scene.ScaleX = gxWidth
            scene.ScaleY = gxHeight
            scene.Dirty = False
        End If

        Dim crop As Double = margin * 2 + scene.OriginPixels - pixels
        If crop < margin * 0.25 OrElse crop > margin * 1.75 Then
            Dim origin As Double = Math.Floor(pixels) - margin
            Dim shift As Integer = CInt(origin - scene.OriginPixels)
            Dim shifted As Boolean = Math.Abs(shift) < imageHeight AndAlso scene.Surface IsNot Nothing AndAlso scene.Surface.ShiftRows(shift)
            Using graphics As Graphics = Graphics.FromImage(scene.Image)
                If shifted Then
                    Dim exposed As Rectangle = If(shift > 0,
                        New Rectangle(0, 0, width, shift),
                        New Rectangle(0, imageHeight + shift, width, -shift))
                    graphics.SetClip(exposed)
                    RenderChartPanel(index, exposed, graphics, imageHeight, -origin / gxHeight, False)
                Else
                    RenderChartPanel(index, New Rectangle(0, 0, width, imageHeight), graphics, imageHeight, -origin / gxHeight, False)
                End If
            End Using
            scene.OriginPixels = origin
        End If
        Return scene
    End Function

    Private Function PaintPlaybackScene(ByVal index As Integer, ByVal bounds As Rectangle, ByVal canvas As Graphics) As Boolean
        If Not CanCachePlaybackScene() OrElse spMain(index).Width <= 0 OrElse spMain(index).Height <= 0 Then Return False
        Dim started As Long = Stopwatch.GetTimestamp()
        Dim scene As ScrollScene = EnsurePlaybackScene(index)
        Dim scroll As Double = ViewportScroll(index)
        Dim crop As Double = scene.Margin * 2 + scene.OriginPixels + scroll * gxHeight
        Dim state As Drawing2D.GraphicsState = canvas.Save()
        Try
            Dim painted As Boolean = scene.Surface IsNot Nothing AndAlso scene.Surface.Paint(canvas, bounds, scene.Width, scene.ViewHeight, crop)
            lastPlaybackSceneNative = painted
            If Not painted Then
            canvas.FillRectangle(vo.Bg, bounds)
            canvas.InterpolationMode = Drawing2D.InterpolationMode.Bilinear
            canvas.PixelOffsetMode = Drawing2D.PixelOffsetMode.Half
            canvas.SetClip(New Rectangle(0, 0, scene.Width, scene.ViewHeight), Drawing2D.CombineMode.Intersect)
            canvas.TranslateTransform(0, -CSng(crop - Math.Floor(crop)))
            canvas.DrawImageUnscaled(scene.Image, 0, -CInt(Math.Floor(crop)))
            End If
        Finally
            canvas.Restore(state)
        End Try
        PaintColumnCaptions(canvas, spH(index), scene.Width)
        DrawPlaybackHitEffects(canvas, index, scene.ViewHeight, scene.Width)
        DrawPlaybackLine(canvas, scroll, scene.ViewHeight, scene.Width)
        lastPlaybackSceneMilliseconds = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency
        Return True
    End Function

    Private Sub PaintColumnCaptions(ByVal canvas As Graphics, ByVal scrollX As Integer, ByVal width As Integer)
        If Not gShowC Then Return
        For i As Integer = 0 To gCol
            If nLeft(i + 1) * gxWidth - scrollX * gxWidth + 1 < 0 Then Continue For
            If nLeft(i) * gxWidth - scrollX * gxWidth + 1 > width Then Exit For
            If nLength(i) > 0 Then canvas.DrawString(nTitle(i), vo.ColumnTitleFont, vo.ColumnTitle, nLeft(i) * gxWidth - scrollX * gxWidth, 0)
        Next
    End Sub
End Class

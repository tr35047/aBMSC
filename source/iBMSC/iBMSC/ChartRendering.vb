Option Strict On

' Windows owns the paint buffer and merges successive invalidations during scrolling.
Public Class ChartPanel
    Inherits System.Windows.Forms.Panel
    Public Sub New()
        SetStyle(ControlStyles.UserPaint Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
        UpdateStyles()
    End Sub
    Protected Overrides Sub OnPaintBackground(ByVal e As PaintEventArgs)
        ' The chart paints the complete dirty region in OnPaint.
    End Sub
End Class

' Sorted scoring positions support seeking and scrolling without scanning notes
' on every paint. Equal-position notes are counted only after crossing the line.
Public NotInheritable Class ChartComboIndex
    Private ReadOnly positions As Double()

    Public Sub New(ByVal source As Double())
        positions = CType(source.Clone(), Double())
        Array.Sort(positions)
    End Sub

    Public Function Before(ByVal position As Double) As Integer
        Dim first As Integer = 0, last As Integer = positions.Length
        While first < last
            Dim middle As Integer = first + (last - first) \ 2
            If positions(middle) < position Then
                first = middle + 1
            Else
                last = middle
            End If
        End While
        Return first
    End Function
End Class

' An interval tree retains long notes that start before the viewport without scanning
' the rest of the chart. Leaves retain the chart's original drawing order.
Public Class ChartNoteIndex
    Private ReadOnly starts As Double()
    Private ReadOnly maximumEnd As Double()
    Private ReadOnly ends As Double()
    Private ReadOnly sorted As Boolean = True
    Public Sub New(ByVal positions As Double(), ByVal ends As Double())
        If positions.Length <> ends.Length Then Throw New ArgumentException("Mismatched note arrays")
        starts = CType(positions.Clone(), Double())
        Me.ends = CType(ends.Clone(), Double())
        For i As Integer = 1 To positions.Length - 1
            If positions(i) < positions(i - 1) Then sorted = False
        Next
        maximumEnd = New Double(Math.Max(1, positions.Length * 4) - 1) {}
        If positions.Length > 0 Then Build(1, 0, positions.Length - 1, ends)
    End Sub
    Private Function Build(ByVal node As Integer, ByVal first As Integer, ByVal last As Integer, ByVal ends As Double()) As Double
        If first = last Then
            maximumEnd(node) = Math.Max(starts(first), ends(first))
        Else
            Dim middle As Integer = (first + last) \ 2
            maximumEnd(node) = Math.Max(Build(node * 2, first, middle, ends), Build(node * 2 + 1, middle + 1, last, ends))
        End If
        Return maximumEnd(node)
    End Function
    Public Sub Query(ByVal lower As Double, ByVal upper As Double, ByVal result As List(Of Integer))
        result.Clear()
        If Not sorted Then
            For i As Integer = 0 To starts.Length - 1
                If starts(i) <= upper AndAlso Math.Max(starts(i), ends(i)) >= lower Then result.Add(i)
            Next
            Return
        End If
        If starts.Length > 0 Then Visit(1, 0, starts.Length - 1, lower, upper, result)
    End Sub
    Private Sub Visit(ByVal node As Integer, ByVal first As Integer, ByVal last As Integer, ByVal lower As Double, ByVal upper As Double, ByVal result As List(Of Integer))
        If starts(first) > upper OrElse maximumEnd(node) < lower Then Return
        If first = last Then
            result.Add(first)
            Return
        End If
        Dim middle As Integer = (first + last) \ 2
        Visit(node * 2, first, middle, lower, upper, result)
        Visit(node * 2 + 1, middle + 1, last, lower, upper, result)
    End Sub
End Class

Friend Class PaintResources
    Implements IDisposable
    Private ReadOnly items As New List(Of IDisposable)
    Public Function Own(Of T As IDisposable)(ByVal resource As T) As T
        items.Add(resource)
        Return resource
    End Function
    Public Sub Dispose() Implements IDisposable.Dispose
        For Each item As IDisposable In items
            item.Dispose()
        Next
    End Sub
End Class

Partial Public Class Form1
    Private chartIndex As ChartNoteIndex
    Private chartIndexSource As Note()
    Private chartIndexDirty As Boolean = True
    Private chartIndexNt As Boolean
    Private chartComboIndex As ChartComboIndex
    Private waveformTimeline As PlaybackTimeline
    Private waveformOrigin As Double
    Private ReadOnly visibleNotes As New List(Of Integer)
    Private ReadOnly hoverNotes As New List(Of Integer)
    Private waveformLeft As PointF()() = {Nothing, Nothing, Nothing}
    Private waveformRight As PointF()() = {Nothing, Nothing, Nothing}
    Private ReadOnly labelImages As New Dictionary(Of Integer, Dictionary(Of String, Bitmap))
    Private labelFont As Font
    Private labelBytes As Long
    Private Class NoteHead
        Public Width As Single
        Public Height As Integer
        Public Bright As Color
        Public Dark As Color
        Public Image As Bitmap
        Public Font As Font
        Public LabelX As Integer
        Public LabelY As Integer
        Public TextColor As Color
        Public Bytes As Long
        Public ReadOnly Labels As New Dictionary(Of String, NoteSprite)
    End Class
    Private Class NoteSprite
        Public Image As Bitmap
        Public X As Integer
        Public Y As Integer
    End Class
    Private ReadOnly noteHeads As New Dictionary(Of Integer, NoteHead)
    Private headBytes As Long

    Private Sub DrawCachedNoteHead(ByVal note As Note, ByVal canvas As Graphics, ByVal scrollX As Long, ByVal scrollY As Double, ByVal height As Integer, ByVal isLong As Boolean)
        If headBytes > 16777216 Then ClearNoteHeads()
        Dim alpha As Single = If(note.Hidden, vo.kOpacity, 1.0F)
        Dim column As Column = nCol(note.ColumnIndex)
        Dim bright As Color = If(isLong, column.getLongBright(alpha), column.getBright(alpha))
        Dim dark As Color = If(isLong, column.getLongDark(alpha), column.getDark(alpha))
        Dim width As Single = nLength(note.ColumnIndex) * gxWidth
        Dim key As Integer = (note.ColumnIndex << 2) Or If(note.Hidden, 1, 0) Or If(isLong, 2, 0)
        Dim labelX As Integer = If(isLong, vo.kLabelHShiftL, vo.kLabelHShift)
        Dim textColor As Color = If(isLong, column.cLText, column.cText)
        Dim head As NoteHead = Nothing
        If noteHeads.TryGetValue(key, head) Then
            If head.Width <> width OrElse head.Height <> vo.kHeight OrElse head.Bright <> bright OrElse head.Dark <> dark OrElse
               Not ReferenceEquals(head.Font, vo.kFont) OrElse head.LabelX <> labelX OrElse head.LabelY <> vo.kLabelVShift OrElse head.TextColor <> textColor Then
                headBytes -= head.Bytes
                DisposeNoteHead(head)
                noteHeads.Remove(key)
                head = Nothing
            End If
        End If
        If head Is Nothing Then
            Dim image As New Bitmap(Math.Max(1, CInt(Math.Ceiling(width)) + 2), vo.kHeight + 2, Imaging.PixelFormat.Format32bppPArgb)
            Using graphics As Graphics = Graphics.FromImage(image), pen As New Pen(bright),
                  brush As New Drawing2D.LinearGradientBrush(New Point(0, -10), New Point(CInt(width), vo.kHeight + 10), bright, dark)
                graphics.FillRectangle(brush, 2, 1, width - 3, vo.kHeight - 1)
                graphics.DrawRectangle(pen, 1, 0, width - 2, vo.kHeight)
            End Using
            head = New NoteHead With {.Width = width, .Height = vo.kHeight, .Bright = bright, .Dark = dark, .Image = image,
                                     .Font = vo.kFont, .LabelX = labelX, .LabelY = vo.kLabelVShift, .TextColor = textColor,
                                     .Bytes = CLng(image.Width) * image.Height * 4}
            noteHeads.Add(key, head)
            headBytes += head.Bytes
        End If
        Dim x As Integer = HorizontalPositiontoDisplay(nLeft(note.ColumnIndex), scrollX)
        Dim y As Integer = VerticalPositiontoDisplay(note.VPosition, scrollY, height) - vo.kHeight
        Dim text As String = CStr(If(nNumericLabel(note.ColumnIndex), CObj(note.Value / 10000.0), CObj(C10to36(note.Value \ 10000))))
        If ShowFileName AndAlso Not nNumericLabel(note.ColumnIndex) AndAlso Not String.IsNullOrEmpty(hWAV(note.Value \ 10000)) Then text = Path.GetFileNameWithoutExtension(hWAV(note.Value \ 10000))
        Dim sprite As NoteSprite = Nothing
        If Not head.Labels.TryGetValue(text, sprite) Then
            Dim size As SizeF = canvas.MeasureString(text, vo.kFont)
            If size.Width > 512 OrElse size.Height > 128 Then
                canvas.DrawImageUnscaled(head.Image, x, y)
                DrawCachedNoteLabel(canvas, text, textColor, x + labelX, y + vo.kLabelVShift)
                Return
            End If
            Dim left As Integer = Math.Min(0, labelX)
            Dim top As Integer = Math.Min(0, vo.kLabelVShift)
            Dim imageWidth As Integer = Math.Max(head.Image.Width, labelX + CInt(Math.Ceiling(size.Width)) + 4) - left
            Dim imageHeight As Integer = Math.Max(head.Image.Height, vo.kLabelVShift + CInt(Math.Ceiling(size.Height)) + 4) - top
            Dim image As New Bitmap(imageWidth, imageHeight, Imaging.PixelFormat.Format32bppPArgb)
            Using graphics As Graphics = Graphics.FromImage(image), brush As New SolidBrush(textColor)
                graphics.DrawImageUnscaled(head.Image, -left, -top)
                graphics.TextRenderingHint = canvas.TextRenderingHint
                graphics.DrawString(text, vo.kFont, brush, labelX - left, vo.kLabelVShift - top)
            End Using
            sprite = New NoteSprite With {.Image = image, .X = left, .Y = top}
            head.Labels.Add(text, sprite)
            Dim bytes As Long = CLng(imageWidth) * imageHeight * 4
            head.Bytes += bytes
            headBytes += bytes
        End If
        canvas.DrawImageUnscaled(sprite.Image, x + sprite.X, y + sprite.Y)
    End Sub

    Private Sub DisposeNoteHead(ByVal head As NoteHead)
        head.Image.Dispose()
        For Each sprite As NoteSprite In head.Labels.Values
            sprite.Image.Dispose()
        Next
    End Sub

    Private Sub ClearNoteHeads()
        For Each head As NoteHead In noteHeads.Values
            DisposeNoteHead(head)
        Next
        noteHeads.Clear()
        headBytes = 0
    End Sub

    Private Sub InvalidateChartIndex()
        chartIndexDirty = True
        InvalidatePlaybackScenes()
    End Sub

    Private Sub EnsureChartIndex()
        If Not chartIndexDirty AndAlso ReferenceEquals(chartIndexSource, K) AndAlso chartIndexNt = NTInput Then Return
        Dim starts(K.Length - 1) As Double
        Dim ends(K.Length - 1) As Double
        Dim changes As New List(Of PlaybackNote)
        Dim combos As New List(Of Double)
        waveformOrigin = -1
        For i As Integer = 0 To K.Length - 1
            starts(i) = K(i).VPosition
            ends(i) = starts(i)
            If NTInput Then
                ends(i) += K(i).Length
            End If
            If K(i).PairWithI > 0 AndAlso K(i).PairWithI < K.Length Then
                ends(i) = Math.Max(ends(i), K(K(i).PairWithI).VPosition)
            End If
            If i > 0 Then
                Dim units As Integer = TotalNoteUnits(K(i))
                If units > 0 Then combos.Add(starts(i))
                If units = 2 Then combos.Add(starts(i) + K(i).Length)
            End If
            If i > 0 AndAlso K(i).ColumnIndex = niBPM AndAlso K(i).Value > 0 Then
                changes.Add(New PlaybackNote With {.Position = K(i).VPosition, .Kind = 1, .Value = K(i).Value / 10000.0})
            End If
            If waveformOrigin < 0 AndAlso K(i).ColumnIndex >= niB Then waveformOrigin = K(i).VPosition
        Next
        chartIndex = New ChartNoteIndex(starts, ends)
        chartComboIndex = New ChartComboIndex(combos.ToArray())
        waveformTimeline = New PlaybackTimeline(changes.ToArray(), Math.Max(0.0001, K(0).Value / 10000.0), 0)
        chartIndexSource = K
        chartIndexNt = NTInput
        chartIndexDirty = False
    End Sub

    Private Sub PaintChartNotes(ByVal canvas As Graphics, ByVal scrollX As Integer, ByVal scrollY As Double, ByVal height As Integer, Optional ByVal top As Integer = 0, Optional ByVal bottom As Integer = -1)
        EnsureChartIndex()
        If bottom < 0 Then bottom = height
        chartIndex.Query(-scrollY + (height - bottom - vo.kHeight) / gxHeight, -scrollY + (height - top) / gxHeight, visibleNotes)
        For Each i As Integer In visibleNotes
            If NTInput Then DrawNoteNT(K(i), canvas, scrollX, scrollY, height) Else DrawNote(K(i), canvas, scrollX, scrollY, height)
        Next
    End Sub

    Private Sub PaintChartWaveform(ByVal canvas As Graphics, ByVal panelIndex As Integer, ByVal height As Integer, ByVal scrollY As Double, Optional ByVal subpixel As Single = 0, Optional ByVal top As Integer = 0, Optional ByVal bottom As Integer = -1)
        If wWavL Is Nothing OrElse wWavR Is Nothing OrElse wPrecision <= 0 Then Return
        EnsureChartIndex()
        If wLock AndAlso waveformOrigin >= 0 Then wPosition = waveformOrigin
        If bottom < 0 Then bottom = height
        Dim pointCount As Integer = (bottom - top) * wPrecision + 1
        If waveformLeft(panelIndex) Is Nothing OrElse waveformLeft(panelIndex).Length <> pointCount Then
            waveformLeft(panelIndex) = New PointF(pointCount - 1) {}
            waveformRight(panelIndex) = New PointF(pointCount - 1) {}
        End If
        Dim left As PointF() = waveformLeft(panelIndex)
        Dim right As PointF() = waveformRight(panelIndex)
        Dim originSeconds As Double = waveformTimeline.TimeAt(wPosition)
        For i As Integer = 0 To pointCount - 1
            Dim y As Single = top + CSng(i / CDbl(wPrecision)) - subpixel
            Dim position As Double = (height - y - 1) / gxHeight - scrollY
            Dim sample As Double = (waveformTimeline.TimeAt(position) - originSeconds) * wSampleRate
            Dim xLeft As Single = wLeft
            Dim xRight As Single = wLeft
            If sample >= 0 AndAlso sample < Math.Min(wWavL.Length, wWavR.Length) Then
                Dim index As Integer = CInt(Math.Floor(sample))
                xLeft += CSng(wWavL(index) / 65536.0 * wWidth)
                xRight += CSng(wWavR(index) / 65536.0 * wWidth)
            End If
            left(i) = New PointF(xLeft, y)
            right(i) = New PointF(xRight, y)
        Next
        If pointCount > 1 Then
            canvas.DrawLines(vo.pBGMWav, left)
            canvas.DrawLines(vo.pBGMWav, right)
        End If
    End Sub

    Private Sub DrawCachedNoteLabel(ByVal canvas As Graphics, ByVal text As String, ByVal color As Color, ByVal x As Single, ByVal y As Single)
        If Not ReferenceEquals(labelFont, vo.kFont) Then
            ClearNoteLabels()
            labelFont = vo.kFont
        End If
        Dim labels As Dictionary(Of String, Bitmap) = Nothing
        If Not labelImages.TryGetValue(color.ToArgb(), labels) Then
            labels = New Dictionary(Of String, Bitmap)
            labelImages.Add(color.ToArgb(), labels)
        End If
        Dim bitmap As Bitmap = Nothing
        If Not labels.TryGetValue(text, bitmap) Then
            Dim size As SizeF = canvas.MeasureString(text, vo.kFont)
            Dim width As Integer = CInt(Math.Ceiling(size.Width)) + 4
            Dim height As Integer = CInt(Math.Ceiling(size.Height)) + 4
            If width > 512 OrElse height > 128 Then
                Using brush As New SolidBrush(color)
                    canvas.DrawString(text, vo.kFont, brush, x, y)
                End Using
                Return
            End If
            If labelBytes + CLng(width) * height * 4 > 8388608 Then
                ClearNoteLabels()
                labelImages.Add(color.ToArgb(), labels)
            End If
            bitmap = New Bitmap(Math.Max(1, width), Math.Max(1, height), Imaging.PixelFormat.Format32bppPArgb)
            Using imageGraphics As Graphics = Graphics.FromImage(bitmap), brush As New SolidBrush(color)
                imageGraphics.TextRenderingHint = canvas.TextRenderingHint
                imageGraphics.DrawString(text, vo.kFont, brush, 0, 0)
            End Using
            labels.Add(text, bitmap)
            labelBytes += CLng(width) * height * 4
        End If
        canvas.DrawImageUnscaled(bitmap, CInt(x), CInt(y))
    End Sub

    Private Sub ClearNoteLabels()
        For Each labels As Dictionary(Of String, Bitmap) In labelImages.Values
            For Each bitmap As Bitmap In labels.Values
                bitmap.Dispose()
            Next
            labels.Clear()
        Next
        labelImages.Clear()
        labelBytes = 0
    End Sub
End Class

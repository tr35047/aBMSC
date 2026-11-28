Option Strict On

Partial Public Class Form1
    Private Const JudgmentComboX As Integer = 700
    Private ReadOnly judgmentComboFont As New Font("Segoe UI", 18, FontStyle.Bold, GraphicsUnit.Pixel)
    Private judgmentComboImage As Bitmap
    Private judgmentComboValue As Integer = -1
    Private judgmentComboTextWidth As Integer

    Private Function ComboAtJudgmentLine(ByVal scroll As Double, ByVal height As Integer) As Integer
        EnsureChartIndex()
        Dim position As Double = (height - 1 - JudgmentLineY(height)) / gxHeight - scroll
        Return chartComboIndex.Before(position)
    End Function

    Private Sub DrawJudgmentCombo(ByVal canvas As Graphics, ByVal scroll As Double, ByVal height As Integer, ByVal width As Integer)
        If width <= JudgmentComboX OrElse height <= 0 Then Return
        Dim combo As Integer = ComboAtJudgmentLine(scroll, height)
        If judgmentComboImage Is Nothing Then
            judgmentComboImage = New Bitmap(256, judgmentComboFont.Height + 4, Imaging.PixelFormat.Format32bppPArgb)
        End If
        If combo <> judgmentComboValue Then
            Using graphics As Graphics = Graphics.FromImage(judgmentComboImage)
                graphics.Clear(Color.Transparent)
                graphics.TextRenderingHint = Drawing.Text.TextRenderingHint.AntiAliasGridFit
                Dim text As String = "Combo：" & combo.ToString(Globalization.CultureInfo.InvariantCulture)
                Using brush As New SolidBrush(Color.FromArgb(90, 230, 180)), format As StringFormat = StringFormat.GenericTypographic
                    judgmentComboTextWidth = CInt(Math.Ceiling(graphics.MeasureString(text, judgmentComboFont, Integer.MaxValue, format).Width)) + 2
                    graphics.DrawString(text, judgmentComboFont, Brushes.Black, 1.0F, 1.0F, format)
                    graphics.DrawString(text, judgmentComboFont, brush, 0.0F, 0.0F, format)
                End Using
            End Using
            judgmentComboValue = combo
        End If
        Dim available As Integer = width - JudgmentComboX
        If available >= judgmentComboTextWidth Then
            canvas.DrawImageUnscaled(judgmentComboImage, JudgmentComboX, CInt(Math.Floor(JudgmentLineY(height))) - judgmentComboImage.Height - 5)
        Else
            Dim imageHeight As Single = CSng(judgmentComboImage.Height * available / CDbl(judgmentComboTextWidth))
            Dim target As New RectangleF(JudgmentComboX, CSng(JudgmentLineY(height)) - imageHeight - 5, available, imageHeight)
            canvas.DrawImage(judgmentComboImage, target, New RectangleF(0, 0, judgmentComboTextWidth, judgmentComboImage.Height), GraphicsUnit.Pixel)
        End If
    End Sub

    Private Sub DisposeJudgmentCombo(ByVal sender As Object, ByVal e As EventArgs) Handles Me.Disposed
        If judgmentComboImage IsNot Nothing Then judgmentComboImage.Dispose()
        judgmentComboFont.Dispose()
    End Sub
End Class

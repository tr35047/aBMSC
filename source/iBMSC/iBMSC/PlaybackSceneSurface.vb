Option Strict On

' Scroll a cached opaque surface with two integer blits. Constant-alpha blending
' of adjacent source rows supplies continuous subpixel movement without resampling
' the whole bitmap through GDI+ on every frame.
Friend NotInheritable Class PlaybackSceneSurface
    Implements IDisposable
    Private dc As IntPtr
    Private bitmap As IntPtr
    Private previousBitmap As IntPtr
    Private imageView As Bitmap
    Private frameSurface As PlaybackSceneSurface
    Public Property LastPaintFailure As String
    Private ReadOnly surfaceWidth As Integer
    Private ReadOnly surfaceHeight As Integer
    Public ReadOnly Property Image As Bitmap
        Get
            Return imageView
        End Get
    End Property
    <StructLayout(LayoutKind.Sequential)>
    Private Structure BitmapInfo
        Public Size As UInteger
        Public Width As Integer
        Public Height As Integer
        Public Planes As UShort
        Public Bits As UShort
        Public Compression As UInteger
        Public ImageSize As UInteger
        Public XPixels As Integer
        Public YPixels As Integer
        Public Colors As UInteger
        Public ImportantColors As UInteger
    End Structure
    <DllImport("gdi32.dll")>
    Private Shared Function CreateDIBSection(ByVal target As IntPtr, ByRef info As BitmapInfo, ByVal usage As UInteger, ByRef bits As IntPtr, ByVal section As IntPtr, ByVal offset As UInteger) As IntPtr
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function GdiFlush() As Boolean
    End Function
    <StructLayout(LayoutKind.Sequential, Pack:=1)>
    Private Structure BlendFunction
        Public Operation As Byte
        Public Flags As Byte
        Public Alpha As Byte
        Public Format As Byte
    End Structure
    <DllImport("gdi32.dll")>
    Private Shared Function CreateCompatibleDC(ByVal source As IntPtr) As IntPtr
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function SelectObject(ByVal target As IntPtr, ByVal value As IntPtr) As IntPtr
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function DeleteObject(ByVal value As IntPtr) As Boolean
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function DeleteDC(ByVal value As IntPtr) As Boolean
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function SaveDC(ByVal target As IntPtr) As Integer
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function RestoreDC(ByVal target As IntPtr, ByVal state As Integer) As Boolean
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function IntersectClipRect(ByVal target As IntPtr, ByVal left As Integer, ByVal top As Integer, ByVal right As Integer, ByVal bottom As Integer) As Integer
    End Function
    <DllImport("gdi32.dll")>
    Private Shared Function BitBlt(ByVal target As IntPtr, ByVal x As Integer, ByVal y As Integer, ByVal width As Integer, ByVal height As Integer, ByVal source As IntPtr, ByVal sourceX As Integer, ByVal sourceY As Integer, ByVal mode As UInteger) As Boolean
    End Function
    <DllImport("msimg32.dll")>
    Private Shared Function AlphaBlend(ByVal target As IntPtr, ByVal x As Integer, ByVal y As Integer, ByVal width As Integer, ByVal height As Integer, ByVal source As IntPtr, ByVal sourceX As Integer, ByVal sourceY As Integer, ByVal sourceWidth As Integer, ByVal sourceHeight As Integer, ByVal blend As BlendFunction) As Boolean
    End Function

    Public Sub New(ByVal image As Bitmap)
        Me.New(image.Width, image.Height)
        Using graphics As Graphics = Graphics.FromImage(imageView)
            graphics.DrawImageUnscaled(image, 0, 0)
        End Using
    End Sub

    Public Sub New(ByVal width As Integer, ByVal height As Integer)
        surfaceWidth = width
        surfaceHeight = height
        Try
            dc = CreateCompatibleDC(IntPtr.Zero)
            Dim info As New BitmapInfo With {.Size = 40, .Width = width, .Height = -height, .Planes = 1, .Bits = 32}
            Dim bits As IntPtr
            bitmap = CreateDIBSection(IntPtr.Zero, info, 0UI, bits, IntPtr.Zero, 0UI)
            If bitmap = IntPtr.Zero OrElse bits = IntPtr.Zero Then Throw New InvalidOperationException("Scene surface unavailable")
            previousBitmap = SelectObject(dc, bitmap)
            If dc = IntPtr.Zero OrElse previousBitmap = IntPtr.Zero OrElse previousBitmap = New IntPtr(-1) Then Throw New InvalidOperationException("Scene surface unavailable")
            imageView = New Bitmap(width, height, width * 4, Imaging.PixelFormat.Format32bppPArgb, bits)
        Catch
            Dispose()
            Throw
        End Try
    End Sub

    Public Function ShiftRows(ByVal shift As Integer) As Boolean
        GdiFlush()
        Dim copied As Boolean = BitBlt(dc, 0, Math.Max(0, shift), surfaceWidth, surfaceHeight - Math.Abs(shift), dc, 0, Math.Max(0, -shift), &HCC0020UI)
        GdiFlush()
        Return copied
    End Function

    Public Function Paint(ByVal graphics As Graphics, ByVal bounds As Rectangle, ByVal width As Integer, ByVal height As Integer, ByVal crop As Double) As Boolean
        Using transform As Drawing2D.Matrix = graphics.Transform
            Dim values As Single() = transform.Elements
            ' GDI+ can report IsIdentity=False for the identity transform used by
            ' a visible WinForms buffer. Check the actual matrix coefficients.
            If Math.Abs(values(0) - 1) > 0.000001 OrElse Math.Abs(values(1)) > 0.000001 OrElse
               Math.Abs(values(2)) > 0.000001 OrElse Math.Abs(values(3) - 1) > 0.000001 OrElse
               Math.Abs(values(4)) > 0.000001 OrElse Math.Abs(values(5)) > 0.000001 Then
                LastPaintFailure = "transform: " & String.Join(",", Array.ConvertAll(Of Single, String)(transform.Elements, Function(value) value.ToString(Globalization.CultureInfo.InvariantCulture)))
                Return False
            End If
        End Using
        LastPaintFailure = ""
        Dim target As IntPtr = graphics.GetHdc()
        Dim saved As Integer = SaveDC(target)
        Try
            IntersectClipRect(target, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom)
            Dim row As Integer = CInt(Math.Floor(crop))
            Dim left As Integer = Math.Max(0, bounds.Left)
            Dim top As Integer = Math.Max(0, bounds.Top)
            Dim drawWidth As Integer = Math.Min(width, bounds.Right) - left
            Dim drawHeight As Integer = Math.Min(height, bounds.Bottom) - top
            If drawWidth <= 0 OrElse drawHeight <= 0 Then Return True
            Dim alpha As Byte = CByte(Math.Round((crop - row) * 255))
            If alpha = 0 Then Return BitBlt(target, left, top, drawWidth, drawHeight, dc, left, row + top, &HCC0020UI)
            ' Blend in a reusable memory DIB, then copy the finished pixels once
            ' to the screen-compatible WinForms buffer.
            If frameSurface Is Nothing Then frameSurface = New PlaybackSceneSurface(width, height)
            If Not BitBlt(frameSurface.dc, left, top, drawWidth, drawHeight, dc, left, row + top, &HCC0020UI) Then Return False
            If Not AlphaBlend(frameSurface.dc, left, top, drawWidth, drawHeight, dc, left, row + top + 1, drawWidth, drawHeight, New BlendFunction With {.Alpha = alpha}) Then Return False
            Return BitBlt(target, left, top, drawWidth, drawHeight, frameSurface.dc, left, top, &HCC0020UI)
        Finally
            RestoreDC(target, saved)
            graphics.ReleaseHdc(target)
        End Try
    End Function

    Public Sub Dispose() Implements IDisposable.Dispose
        If frameSurface IsNot Nothing Then frameSurface.Dispose()
        frameSurface = Nothing
        If imageView IsNot Nothing Then imageView.Dispose()
        imageView = Nothing
        If dc <> IntPtr.Zero AndAlso previousBitmap <> IntPtr.Zero AndAlso previousBitmap <> New IntPtr(-1) Then SelectObject(dc, previousBitmap)
        If bitmap <> IntPtr.Zero Then DeleteObject(bitmap)
        If dc <> IntPtr.Zero Then DeleteDC(dc)
        bitmap = IntPtr.Zero
        dc = IntPtr.Zero
    End Sub
End Class

Option Strict On

Imports System.Threading
Imports Microsoft.Win32.SafeHandles

' Sample the chart for the next display frame, independently of UI dispatch jitter.
' The primary monitor uses DWM's refresh phase; an absolute timer is the fallback.
Public NotInheritable Class PlaybackFrameSchedule
    Private ReadOnly origin As Double
    Private ReadOnly interval As Double
    Private lastFrame As Long = -1
    Public Sub New(ByVal frameRate As Double, ByVal origin As Double)
        If frameRate < 24 OrElse frameRate > 360 OrElse Double.IsNaN(frameRate) Then Throw New ArgumentOutOfRangeException("frameRate")
        Me.origin = origin
        interval = 1 / frameRate
    End Sub
    Public Function NextFrame(ByVal wakeTimestamp As Double) As Double
        Dim frame As Long = Math.Max(lastFrame + 1, CLng(Math.Floor((wakeTimestamp - origin) / interval + 0.5)))
        lastFrame = frame
        Return origin + (frame + 1) * interval
    End Function
End Class

Friend NotInheritable Class PlaybackFramePump
    Implements IDisposable
    Private ReadOnly owner As Control
    Private ReadOnly callback As Action(Of Double)
    Private ReadOnly stopped As New ManualResetEvent(False)
    Private ReadOnly timer As TimerHandle
    Private ReadOnly worker As Thread
    Private disposed As Integer
    Private queued As Integer
    Private nextPresentation As Double
    Private ReadOnly displayOrigin As Long
    Public Property UsesCompositionClock As Boolean
    Public ReadOnly FrameRate As Double
    Public ReadOnly DisplayDevice As String
    <DllImport("dwmapi.dll", PreserveSig:=True)>
    Private Shared Function DwmGetCompositionTimingInfo(ByVal window As IntPtr, ByRef timing As CompositionTiming) As Integer
    End Function
    ' DWM_TIMING_INFO is packed to one byte on both x86 and x64.
    <StructLayout(LayoutKind.Explicit, Pack:=1, Size:=292)>
    Private Structure CompositionTiming
        <FieldOffset(0)> Public Size As UInteger
        <FieldOffset(4)> Public RefreshNumerator As UInteger
        <FieldOffset(8)> Public RefreshDenominator As UInteger
        <FieldOffset(12)> Public RefreshPeriod As Long
        <FieldOffset(28)> Public VBlank As Long
    End Structure

    <StructLayout(LayoutKind.Explicit, Size:=220)>
    Private Structure DisplayMode
        <FieldOffset(68)> Public Size As UShort
        <FieldOffset(184)> Public Frequency As UInteger
    End Structure
    <DllImport("user32.dll", EntryPoint:="EnumDisplaySettingsW", CharSet:=CharSet.Unicode)>
    Private Shared Function EnumDisplaySettings(ByVal device As String, ByVal mode As Integer, ByRef settings As DisplayMode) As Boolean
    End Function

    Private Shared Function DisplayFrameRate(ByVal device As String) As Double
        Dim settings As New DisplayMode With {.Size = 220}
        If EnumDisplaySettings(device, -1, settings) AndAlso settings.Frequency >= 24 AndAlso settings.Frequency <= 360 Then
            If settings.Frequency = 59 Then Return 60000.0 / 1001.0
            Return settings.Frequency
        End If
        Return 60
    End Function

    Private Class TimerHandle
        Inherits WaitHandle
        Public Sub New(ByVal handle As IntPtr)
            SafeWaitHandle = New SafeWaitHandle(handle, True)
        End Sub
    End Class

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, SetLastError:=True)>
    Private Shared Function CreateWaitableTimerEx(ByVal attributes As IntPtr, ByVal name As String, ByVal flags As UInteger, ByVal access As UInteger) As IntPtr
    End Function
    <DllImport("kernel32.dll", SetLastError:=True)>
    Private Shared Function SetWaitableTimer(ByVal handle As SafeWaitHandle, ByRef dueTime As Long, ByVal period As Integer, ByVal completion As IntPtr, ByVal argument As IntPtr, ByVal resumeFromSleep As Boolean) As Boolean
    End Function

    Public Sub New(ByVal owner As Control, ByVal callback As Action)
        Me.New(owner, Sub(timestamp As Double) callback())
    End Sub

    Public Sub New(ByVal owner As Control, ByVal callback As Action(Of Double))
        Me.owner = owner
        Me.callback = callback
        DisplayDevice = Screen.FromControl(owner).DeviceName
        FrameRate = DisplayFrameRate(DisplayDevice)
        Dim timing As New CompositionTiming With {.Size = 292}
        If DisplayDevice = Screen.PrimaryScreen.DeviceName AndAlso DwmGetCompositionTimingInfo(IntPtr.Zero, timing) = 0 AndAlso timing.VBlank > 0 AndAlso timing.RefreshDenominator > 0 Then
            Dim compositionRate As Double = timing.RefreshNumerator / CDbl(timing.RefreshDenominator)
            If Math.Abs(compositionRate - FrameRate) < FrameRate * 0.02 Then
                FrameRate = compositionRate
                displayOrigin = timing.VBlank
                UsesCompositionClock = True
            End If
        End If
        Dim handle As IntPtr = CreateWaitableTimerEx(IntPtr.Zero, Nothing, 2UI, &H1F0003UI)
        If handle = IntPtr.Zero Then handle = CreateWaitableTimerEx(IntPtr.Zero, Nothing, 0UI, &H1F0003UI)
        If handle = IntPtr.Zero Then
            stopped.Dispose()
            Throw New System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error())
        End If
        timer = New TimerHandle(handle)
        worker = New Thread(AddressOf Run) With {.IsBackground = True, .Name = "aBMSC playback frames"}
        worker.Start()
    End Sub

    Public ReadOnly Property IsRunning As Boolean
        Get
            Return disposed = 0 AndAlso worker.IsAlive
        End Get
    End Property

    Private Sub Run()
        Dim interval As Double = Stopwatch.Frequency / FrameRate
        Dim now As Double = Stopwatch.GetTimestamp()
        Dim origin As Double = If(UsesCompositionClock, CDbl(displayOrigin), now)
        Dim lead As Double = interval * 0.75
        Dim frame As Double = Math.Floor((now - origin + lead) / interval) + 1
        Dim deadline As Double = origin + frame * interval - lead
        Dim schedule As New PlaybackFrameSchedule(FrameRate, origin / Stopwatch.Frequency)
        Dim waitSet As WaitHandle() = {stopped, timer}
        While Thread.VolatileRead(disposed) = 0
            Dim remaining As Double = deadline - Stopwatch.GetTimestamp()
            Dim due As Long = -CLng(Math.Max(1, remaining * 10000000.0 / Stopwatch.Frequency))
            If Not SetWaitableTimer(timer.SafeWaitHandle, due, 0, IntPtr.Zero, IntPtr.Zero, False) Then Return
            If WaitHandle.WaitAny(waitSet) = 0 Then Return
            now = Stopwatch.GetTimestamp()
            If now < deadline Then Continue While
            Dim presentation As Double = schedule.NextFrame(now / Stopwatch.Frequency)
            deadline = (presentation + 1 / FrameRate) * Stopwatch.Frequency - lead
            QueueFrame(presentation)
        End While
    End Sub

    Private Sub QueueFrame(ByVal timestamp As Double)
        Interlocked.Exchange(nextPresentation, timestamp)
        If Interlocked.CompareExchange(queued, 1, 0) <> 0 Then Return
        Try
            owner.BeginInvoke(New Action(AddressOf Dispatch))
        Catch ex As InvalidOperationException
            Interlocked.Exchange(queued, 0)
        End Try
    End Sub

    Private Sub Dispatch()
        Try
            If Thread.VolatileRead(disposed) = 0 Then
                Dim timestamp As Double = Interlocked.CompareExchange(nextPresentation, 0, 0)
                Dim now As Double = Stopwatch.GetTimestamp() / CDbl(Stopwatch.Frequency)
                If timestamp < now Then timestamp += Math.Ceiling((now - timestamp) * FrameRate) / FrameRate
                callback(timestamp)
            End If
        Finally
            Interlocked.Exchange(queued, 0)
        End Try
    End Sub

    Public Sub Dispose() Implements IDisposable.Dispose
        If Interlocked.Exchange(disposed, 1) <> 0 Then Return
        stopped.Set()
        If worker.Join(250) Then
            CloseHandles()
        Else
            ThreadPool.QueueUserWorkItem(Sub(state) CloseAfterWorker())
        End If
    End Sub

    Private Sub CloseAfterWorker()
        worker.Join()
        CloseHandles()
    End Sub

    Private Sub CloseHandles()
        timer.Dispose()
        stopped.Dispose()
    End Sub
End Class

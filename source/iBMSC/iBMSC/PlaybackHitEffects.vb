Option Strict On

' UI-thread event cursor. Lifetimes use presentation seconds, not chart speed.
Public NotInheritable Class PlaybackHitEffects
    Public Const Duration As Double = 0.18
    Public Const MaxColumns As Integer = 128
    Private events As PlaybackNote() = {}
    Private cursor As Integer
    Private previousPosition As Double
    Private previousTimestamp As Double = Double.NaN
    Private ReadOnly pulses(MaxColumns - 1) As Double

    Public Sub New()
        Clear()
    End Sub

    Public Sub Clear()
        For i As Integer = 0 To pulses.Length - 1
            pulses(i) = Double.NaN
        Next
        previousTimestamp = Double.NaN
    End Sub

    Public Sub Reset(ByVal notes As PlaybackNote(), ByVal position As Double, Optional ByVal includeStart As Boolean = True)
        Dim sounds As New List(Of PlaybackNote)
        For Each note As PlaybackNote In notes
            If note.Kind = 0 AndAlso note.ColumnIndex >= 4 AndAlso note.ColumnIndex < MaxColumns Then sounds.Add(note)
        Next
        events = sounds.ToArray()
        Array.Sort(events, Function(a, b) a.Position.CompareTo(b.Position))
        Seek(position, includeStart)
    End Sub

    Public Sub Seek(ByVal position As Double, Optional ByVal includeStart As Boolean = False)
        Clear()
        previousPosition = position
        Dim first As Integer = 0, last As Integer = events.Length
        While first < last
            Dim middle As Integer = first + (last - first) \ 2
            If events(middle).Position < position OrElse (Not includeStart AndAlso events(middle).Position = position) Then
                first = middle + 1
            Else
                last = middle
            End If
        End While
        cursor = first
    End Sub

    Public Sub Advance(ByVal position As Double, ByVal timestamp As Double)
        If position < previousPosition Then
            Seek(position)
            previousTimestamp = timestamp
            Return
        End If
        While cursor < events.Length AndAlso events(cursor).Position <= position
            Dim crossedAt As Double = timestamp
            If Not Double.IsNaN(previousTimestamp) AndAlso timestamp >= previousTimestamp AndAlso position > previousPosition Then
                Dim fraction As Double = Math.Max(0, Math.Min(1, (events(cursor).Position - previousPosition) / (position - previousPosition)))
                crossedAt = previousTimestamp + fraction * (timestamp - previousTimestamp)
            End If
            pulses(events(cursor).ColumnIndex) = crossedAt
            cursor += 1
        End While
        previousPosition = position
        previousTimestamp = timestamp
    End Sub

    Public Function Progress(ByVal column As Integer, ByVal timestamp As Double) As Double
        If column < 0 OrElse column >= pulses.Length OrElse Double.IsNaN(pulses(column)) Then Return -1
        Dim age As Double = timestamp - pulses(column)
        If age < 0 OrElse age >= Duration Then Return -1
        Return age / Duration
    End Function

    Public Function HasActive(ByVal timestamp As Double) As Boolean
        For i As Integer = 4 To pulses.Length - 1
            If Progress(i, timestamp) >= 0 Then Return True
        Next
        Return False
    End Function
End Class

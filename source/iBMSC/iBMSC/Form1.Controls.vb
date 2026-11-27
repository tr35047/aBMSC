Partial Public Class Form1
    Private Const ToolbarWidthLimit As Integer = 739
    Private toolbarWrappingInitialized As Boolean
    Private toolbarLayoutBusy As Boolean

    Protected Overrides Function ProcessCmdKey(ByRef message As Message, ByVal keyData As Keys) As Boolean
        If keyData = Keys.Space Then
            Dim receiver As Control = Control.FromHandle(message.HWnd)
            If receiver Is Nothing Then receiver = ActiveControl
            If CanUseSpacePlayback(receiver) Then
                ' Bit 30 is set on keyboard auto-repeat: consume it without toggling.
                If (message.LParam.ToInt64() And (1L << 30)) = 0 Then ToggleSpacePlayback()
                Return True
            End If
        End If
        Return MyBase.ProcessCmdKey(message, keyData)
    End Function

    Private Function CanUseSpacePlayback(ByVal receiver As Control) As Boolean
        Dim current As Control = receiver
        While current IsNot Nothing AndAlso current IsNot Me
            If TypeOf current Is TextBoxBase OrElse TypeOf current Is ComboBox OrElse
               TypeOf current Is UpDownBase OrElse TypeOf current Is DataGridView OrElse
               TypeOf current Is DateTimePicker OrElse TypeOf current Is ButtonBase OrElse
               TypeOf current Is MenuStrip OrElse TypeOf current Is ToolStripDropDown Then Return False
            current = current.Parent
        End While
        For Each strip As ToolStrip In New ToolStrip() {mnMain, TBMain}
            For Each item As ToolStripItem In strip.Items
                Dim dropdown As ToolStripDropDownItem = TryCast(item, ToolStripDropDownItem)
                If dropdown IsNot Nothing AndAlso dropdown.HasDropDownItems AndAlso dropdown.DropDown.Visible Then Return False
            Next
        Next
        Return True
    End Function

    Private Sub ToggleSpacePlayback()
        If playbackLoading Then Return
        If playback Is Nothing Then
            StartPlayback(False)
        Else
            TogglePlaybackPause(Me, EventArgs.Empty)
        End If
    End Sub

    Private Sub InitializeToolbarWrapping()
        If toolbarWrappingInitialized Then Return
        toolbarWrappingInitialized = True
        TBMain.SuspendLayout()
        TBMain.AutoSize = False
        TBMain.CanOverflow = False
        TBMain.GripStyle = ToolStripGripStyle.Hidden
        TBMain.LayoutStyle = ToolStripLayoutStyle.Flow
        Dim flow As FlowLayoutSettings = DirectCast(TBMain.LayoutSettings, FlowLayoutSettings)
        flow.FlowDirection = FlowDirection.LeftToRight
        flow.WrapContents = True
        TBMain.ResumeLayout()
        AddHandler TBMain.Layout, AddressOf ToolbarLayoutChanged
        AddHandler TBMain.Parent.SizeChanged, AddressOf ToolbarLayoutChanged
        UpdateToolbarLayout()
    End Sub

    Private Sub ToolbarLayoutChanged(ByVal sender As Object, ByVal e As EventArgs)
        UpdateToolbarLayout()
    End Sub

    Private Sub UpdateToolbarLayout()
        If Not toolbarWrappingInitialized OrElse toolbarLayoutBusy OrElse TBMain.Parent Is Nothing Then Return
        toolbarLayoutBusy = True
        Try
            Dim width As Integer = Math.Min(ToolbarWidthLimit, Math.Max(32, TBMain.Parent.ClientSize.Width - 6))
            TBMain.MinimumSize = Size.Empty
            TBMain.MaximumSize = New Size(width, 0)
            TBMain.MinimumSize = New Size(width, 0)
            TBMain.Width = width
            TBMain.Height = Math.Max(25, TBMain.GetPreferredSize(New Size(width, 0)).Height)
            TBMain.PerformLayout()
            Dim bottom As Integer = 0
            For Each item As ToolStripItem In TBMain.Items
                If item.Available Then bottom = Math.Max(bottom, item.Bounds.Bottom + item.Margin.Bottom)
            Next
            TBMain.Height = Math.Max(TBMain.Height, bottom + TBMain.Padding.Bottom)
        Finally
            toolbarLayoutBusy = False
        End Try
    End Sub
End Class

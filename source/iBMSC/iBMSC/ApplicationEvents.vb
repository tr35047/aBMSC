Namespace My

    Partial Friend Class MyApplication

        Private Sub MyApplication_Shutdown(ByVal sender As Object, ByVal e As System.EventArgs) Handles Me.Shutdown

        End Sub

        Private Sub MyApplication_Startup(ByVal sender As Object, ByVal e As Microsoft.VisualBasic.ApplicationServices.StartupEventArgs) Handles Me.Startup

        End Sub

        Private Sub MyApplication_UnhandledException(ByVal sender As Object, ByVal e As Microsoft.VisualBasic.ApplicationServices.UnhandledExceptionEventArgs) Handles Me.UnhandledException
            Dim xRes As MsgBoxResult = MsgBox("程序异常。保存备份？", _
                                       MsgBoxStyle.YesNoCancel + MsgBoxStyle.Critical, _
                                       "程序异常")
            If xRes = MsgBoxResult.Cancel Then e.ExitApplication = False
            If xRes = MsgBoxResult.Yes Then
                Dim xFN As String
                Dim xDate As Date = DateTime.Now
                With xDate
                    xFN = "\AutoSave_" & .Year & "_" & .Month & "_" & .Day & "_" & .Hour & "_" & .Minute & "_" & .Second & "_" & .Millisecond & ".IBMSC"
                End With

                'My.Computer.FileSystem.WriteAllText(My.Application.Info.DirectoryPath & xFN, Form1.ExceptionSave, False)
                Form1.ExceptionSave(My.Application.Info.DirectoryPath & xFN)
                MsgBox("备份已保存：" & My.Application.Info.DirectoryPath & xFN, MsgBoxStyle.Information)
            End If
        End Sub
    End Class

End Namespace


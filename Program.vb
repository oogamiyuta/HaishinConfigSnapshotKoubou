Imports System.IO
Imports System.Text.Json
Imports System.Windows.Forms

Public Module Program
    ' 通常起動: GUI(無料版)
    ' --selftest [出力フォルダ]: 自動検証(0=全合格)
    ' --snapshot <対象> <保存先> [ラベル]: GUIなしで1回保存
    ' --demo <対象> <保存先>: 指定フォルダで開く(画面確認用)
    <STAThread>
    Public Function Main(args As String()) As Integer
        Dim selfTestDir As String = Nothing
        Dim demoTarget As String = Nothing
        Dim demoStore As String = Nothing
        Dim i = 0
        While i < args.Length
            Select Case args(i).ToLowerInvariant()
                Case "--selftest"
                    selfTestDir = If(i + 1 < args.Length AndAlso Not args(i + 1).StartsWith("--"), args(i + 1), "selftest-output")
                    i += 1
                Case "--snapshot"
                    If i + 2 >= args.Length Then Return 2
                    Try
                        Dim snap = SnapshotStore.CreateSnapshot(args(i + 1), args(i + 2),
                                                                If(i + 3 < args.Length, args(i + 3), "手動保存"))
                        Console.WriteLine("snapshot: " & snap.FolderPath & " files=" & snap.Manifest.Files.Count.ToString())
                        Return 0
                    Catch ex As Exception
                        Console.Error.WriteLine(ex.Message)
                        Return 1
                    End Try
                Case "--envinfo"
                    If i + 1 >= args.Length Then Return 2
                    Try
                        Dim env = EnvironmentCollector.Collect(args(i + 1),
                                                               If(i + 2 < args.Length, args(i + 2), Nothing))
                        Console.WriteLine(JsonSerializer.Serialize(env, New JsonSerializerOptions With {.WriteIndented = True}))
                        Return 0
                    Catch ex As Exception
                        Console.Error.WriteLine(ex.Message)
                        Return 1
                    End Try
                Case "--demo"
                    If i + 1 < args.Length Then demoTarget = args(i + 1)
                    If i + 2 < args.Length Then demoStore = args(i + 2)
                    i += 2
            End Select
            i += 1
        End While

        If selfTestDir IsNot Nothing Then Return SelfTestRunner.Run(selfTestDir)

        Application.SetHighDpiMode(HighDpiMode.SystemAware)
        Application.EnableVisualStyles()
        Application.SetCompatibleTextRenderingDefault(False)
        AddHandler Application.ThreadException, Sub(sender, e) HandleCrash(e.Exception)
        AddHandler AppDomain.CurrentDomain.UnhandledException,
            Sub(sender, e) HandleCrash(TryCast(e.ExceptionObject, Exception))
        Application.Run(New MainForm(demoTarget, demoStore))
        Return 0
    End Function

    Private Sub HandleCrash(ex As Exception)
        If ex Is Nothing Then Return
        Dim logPath = Diagnostics.SaveCrashLog(ex)
        MessageBox.Show("予期しないエラーが発生しました。" & vbLf & ex.Message & vbLf & vbLf &
                        "クラッシュログ: " & If(String.IsNullOrEmpty(logPath), "(保存できませんでした)", logPath),
                        "エラー", MessageBoxButtons.OK, MessageBoxIcon.Error)
    End Sub
End Module

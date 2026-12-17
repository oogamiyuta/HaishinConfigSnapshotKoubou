Imports System.IO

Public Module Diagnostics
    Public Function SaveCrashLog(ex As Exception) As String
        Try
            Dim dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                   "HaishinConfigSnapshotKoubou")
            Directory.CreateDirectory(dir)
            Dim logPath = Path.Combine(dir, "crash-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & ".log")
            File.WriteAllText(logPath, ex.ToString(), New Text.UTF8Encoding(False))
            Return logPath
        Catch
            Return ""
        End Try
    End Function
End Module

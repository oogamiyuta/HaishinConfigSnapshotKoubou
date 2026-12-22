Imports System.Collections.Generic
Imports System.IO
Imports System.Net
Imports System.Text

''' <summary>
''' 差分レポートのHTML書き出し (hub322 / hub484)。
''' 現在の差分表示結果 (DiffEntry の一覧) を、外部リソースなしの単一HTML
''' ファイルとして書き出す。配信トラブルの後に「いつ・何を・どう変えたか」を
''' アプリ外でも振り返れるようにするための記録用レポート。
''' 値はすべてHTMLエスケープする。レポートに載せるのはファイル名・変更項目・
''' 変更前後の値 (差分表示と同じ保存時/現在のサイズ) のみで、
''' 設定ファイルの内容や秘密情報は含めない。
''' </summary>
Public Module DiffHtmlReport

    ''' <summary>差分一覧からHTMLレポート文字列を組み立てる (純粋関数)。</summary>
    Public Function BuildHtml(snapshot As SnapshotInfo, diffs As List(Of DiffEntry),
                              Optional generatedAt As DateTime? = Nothing) As String
        If snapshot Is Nothing Then Throw New ArgumentNullException(NameOf(snapshot))
        If diffs Is Nothing Then diffs = New List(Of DiffEntry)()
        Dim stamp = If(generatedAt.HasValue, generatedAt.Value, DateTime.Now)
        Dim manifest = snapshot.Manifest

        Dim sameCount = diffs.Where(Function(d) d.Kind = DiffKind.Same).Count()
        Dim changedCount = diffs.Where(Function(d) d.Kind = DiffKind.Changed).Count()
        Dim addedCount = diffs.Where(Function(d) d.Kind = DiffKind.AddedInCurrent).Count()
        Dim removedCount = diffs.Where(Function(d) d.Kind = DiffKind.OnlyInSnapshot).Count()

        Dim sb As New StringBuilder()
        sb.AppendLine("<!DOCTYPE html>")
        sb.AppendLine("<html lang=""ja"">")
        sb.AppendLine("<head>")
        sb.AppendLine("<meta charset=""utf-8"">")
        sb.AppendLine("<title>差分レポート - " & Esc(manifest.Label) & "</title>")
        sb.AppendLine("<style>")
        sb.AppendLine("body{font-family:'Yu Gothic UI',Meiryo,sans-serif;margin:24px;color:#222;background:#fff}")
        sb.AppendLine("h1{font-size:20px;margin:0 0 8px}")
        sb.AppendLine("table{border-collapse:collapse;margin:12px 0}")
        sb.AppendLine("th,td{border:1px solid #bbb;padding:4px 10px;font-size:13px;text-align:left}")
        sb.AppendLine("th{background:#f0f0f0}")
        sb.AppendLine("td.num{text-align:right;font-variant-numeric:tabular-nums}")
        sb.AppendLine("tr.changed{background:#fff3cd}")
        sb.AppendLine("tr.added{background:#d4edda}")
        sb.AppendLine("tr.removed{background:#f8d7da}")
        sb.AppendLine(".meta td:first-child{background:#f7f7f7;font-weight:bold;white-space:nowrap}")
        sb.AppendLine("</style>")
        sb.AppendLine("</head>")
        sb.AppendLine("<body>")
        sb.AppendLine("<h1>スナップショット差分レポート</h1>")
        sb.AppendLine("<table class=""meta"">")
        AppendMetaRow(sb, "スナップショット", manifest.CreatedAt & "  " & manifest.Label)
        AppendMetaRow(sb, "対象", manifest.TargetName)
        If Not String.IsNullOrWhiteSpace(manifest.Memo) Then
            AppendMetaRow(sb, "基準メモ", manifest.Memo)
        End If
        AppendMetaRow(sb, "レポート生成日時", stamp.ToString("yyyy-MM-dd HH:mm:ss"))
        AppendMetaRow(sb, "差分サマリ",
                      "変更 " & changedCount.ToString() & "件 / 追加(現在のみ) " & addedCount.ToString() &
                      "件 / 削除(保存時のみ) " & removedCount.ToString() & "件 / 同一 " & sameCount.ToString() & "件")
        sb.AppendLine("</table>")
        sb.AppendLine("<table>")
        sb.AppendLine("<tr><th>ファイル名</th><th>変更項目</th><th>変更前(保存時サイズ)</th><th>変更後(現在サイズ)</th></tr>")
        If diffs.Count = 0 Then
            sb.AppendLine("<tr><td colspan=""4"">差分はありません</td></tr>")
        End If
        For Each diff In diffs
            Dim rowClass = ""
            Select Case diff.Kind
                Case DiffKind.Changed : rowClass = " class=""changed"""
                Case DiffKind.AddedInCurrent : rowClass = " class=""added"""
                Case DiffKind.OnlyInSnapshot : rowClass = " class=""removed"""
            End Select
            sb.AppendLine("<tr" & rowClass & "><td>" & Esc(diff.RelativePath) & "</td><td>" &
                          Esc(diff.KindText) & "</td><td class=""num"">" & FormatSize(diff.SnapshotSize) &
                          "</td><td class=""num"">" & FormatSize(diff.CurrentSize) & "</td></tr>")
        Next
        sb.AppendLine("</table>")
        sb.AppendLine("<p>サイズはバイト数です。「-」はその側にファイルが存在しないことを示します。このレポートには設定ファイルの内容や秘密情報は含まれていません。</p>")
        sb.AppendLine("</body>")
        sb.AppendLine("</html>")
        Return sb.ToString()
    End Function

    ''' <summary>HTMLレポートをファイルへ書き出す。失敗時はログを残して False を返す。</summary>
    Public Function ExportHtml(snapshot As SnapshotInfo, diffs As List(Of DiffEntry), outputPath As String) As Boolean
        Try
            Dim html = BuildHtml(snapshot, diffs)
            File.WriteAllText(outputPath, html, New UTF8Encoding(False))
            Return True
        Catch ex As Exception
            Diagnostics.SaveCrashLog(ex)
            Return False
        End Try
    End Function

    Private Sub AppendMetaRow(sb As StringBuilder, caption As String, value As String)
        sb.AppendLine("<tr><td>" & Esc(caption) & "</td><td>" & Esc(value) & "</td></tr>")
    End Sub

    Private Function FormatSize(size As Long) As String
        If size < 0 Then Return "-"
        Return size.ToString("#,##0")
    End Function

    Private Function Esc(value As String) As String
        Return WebUtility.HtmlEncode(If(value, ""))
    End Function
End Module

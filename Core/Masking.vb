Imports System.Text.RegularExpressions

''' <summary>
''' 配信キー・トークン等の秘密情報を画面・レポートに出さないためのマスク。
''' 差分表示とレポート出力は必ずここを通す。
''' </summary>
Public Module Masking
    Private ReadOnly SecretKeyPattern As New Regex(
        "(?i)(stream[_ ]?key|api[_ ]?key|access[_ ]?token|auth[_ ]?token|token|password|passwd|secret|credential|private[_ ]?key|配信キー|パスワード|トークン)",
        RegexOptions.Compiled)

    Public Function MaskLine(line As String) As String
        If line Is Nothing Then Return ""
        ' 区切りより前のキー名だけで判定し、値に秘密情報の語があっても通常行は変えない
        Dim keyValue = Regex.Match(line, "^\s*([""'][^""']*[""']|[^:=]+?)\s*[:=]\s*(.*)$")
        If keyValue.Success Then
            Dim keyName = keyValue.Groups(1).Value
            If Not Regex.IsMatch(keyName, "(?i)(key|token|password|passwd|secret|credential|配信キー|パスワード|トークン)") Then Return line
            Dim valueStart = keyValue.Groups(2).Index
            Dim suffix = If(line.TrimEnd().EndsWith(",", StringComparison.Ordinal), ",", "")
            Return line.Substring(0, valueStart) & """********""" & suffix
        End If
        If SecretKeyPattern.IsMatch(line) Then
            ' 形式が読めない行は行ごと伏せる(安全側)
            Return "(秘密情報を含む可能性があるため非表示)"
        End If
        Return line
    End Function

    Public Function MaskText(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim lines = text.Replace(vbCrLf, vbLf).Split(vbLf(0))
        For i = 0 To lines.Length - 1
            lines(i) = MaskLine(lines(i))
        Next
        Return String.Join(vbLf, lines)
    End Function

    Public Function ContainsSecretKey(text As String) As Boolean
        Return text IsNot Nothing AndAlso SecretKeyPattern.IsMatch(text)
    End Function
End Module

Imports System.Collections.Generic
Imports System.IO

''' <summary>スナップショットと現在の設定フォルダの差分。テキスト差分はマスク済みで返す。</summary>
Public Module DiffEngine

    Public Function Compare(snapshot As SnapshotInfo, targetDir As String) As List(Of DiffEntry)
        Dim current = SnapshotStore.ScanCurrent(targetDir)
        Dim result As New List(Of DiffEntry)()
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each entry In snapshot.Manifest.Files
            seen.Add(entry.RelativePath)
            Dim cur As SnapshotFileEntry = Nothing
            If current.TryGetValue(entry.RelativePath, cur) Then
                result.Add(New DiffEntry With {
                    .RelativePath = entry.RelativePath,
                    .Kind = If(cur.Sha256 = entry.Sha256, DiffKind.Same, DiffKind.Changed),
                    .SnapshotSize = entry.Size,
                    .CurrentSize = cur.Size})
            Else
                result.Add(New DiffEntry With {
                    .RelativePath = entry.RelativePath,
                    .Kind = DiffKind.OnlyInSnapshot,
                    .SnapshotSize = entry.Size,
                    .CurrentSize = -1})
            End If
        Next
        For Each pair In current
            If Not seen.Contains(pair.Key) Then
                result.Add(New DiffEntry With {
                    .RelativePath = pair.Key,
                    .Kind = DiffKind.AddedInCurrent,
                    .SnapshotSize = -1,
                    .CurrentSize = pair.Value.Size})
            End If
        Next
        result.Sort(Function(a, b) String.Compare(a.RelativePath, b.RelativePath, StringComparison.OrdinalIgnoreCase))
        Return result
    End Function

    ''' <summary>
    ''' テキストファイルの行差分(- 保存時 / + 現在)。秘密情報はマスク済み。
    ''' 大きすぎる場合は要約だけ返す。
    ''' </summary>
    Public Function TextDiff(snapshotPath As String, currentPath As String) As String
        Dim oldLines As String() = {}
        Dim newLines As String() = {}
        If File.Exists(snapshotPath) Then oldLines = SplitLines(Masking.MaskText(SnapshotStore.ReadTextSafe(snapshotPath)))
        If File.Exists(currentPath) Then newLines = SplitLines(Masking.MaskText(SnapshotStore.ReadTextSafe(currentPath)))
        If oldLines.Length > 2000 OrElse newLines.Length > 2000 Then
            Return "(行数が多いためテキスト差分は省略しました。保存時 " & oldLines.Length.ToString() &
                   "行 / 現在 " & newLines.Length.ToString() & "行)"
        End If
        Dim lcs = ComputeLcsTable(oldLines, newLines)
        Dim output As New List(Of String)()
        Dim i = 0, j = 0
        While i < oldLines.Length AndAlso j < newLines.Length
            If oldLines(i) = newLines(j) Then
                output.Add("  " & oldLines(i)) : i += 1 : j += 1
            ElseIf lcs(i + 1, j) >= lcs(i, j + 1) Then
                output.Add("- " & oldLines(i)) : i += 1
            Else
                output.Add("+ " & newLines(j)) : j += 1
            End If
        End While
        While i < oldLines.Length
            output.Add("- " & oldLines(i)) : i += 1
        End While
        While j < newLines.Length
            output.Add("+ " & newLines(j)) : j += 1
        End While
        Return String.Join(vbLf, output)
    End Function

    Private Function SplitLines(text As String) As String()
        If text = "" Then Return {}
        Return text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(vbLf(0))
    End Function

    Private Function ComputeLcsTable(a As String(), b As String()) As Integer(,)
        Dim table(a.Length, b.Length) As Integer
        For i = a.Length - 1 To 0 Step -1
            For j = b.Length - 1 To 0 Step -1
                If a(i) = b(j) Then
                    table(i, j) = table(i + 1, j + 1) + 1
                Else
                    table(i, j) = Math.Max(table(i + 1, j), table(i, j + 1))
                End If
            Next
        Next
        Return table
    End Function
End Module

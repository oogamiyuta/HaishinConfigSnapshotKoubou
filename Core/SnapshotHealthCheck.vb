Imports System.Collections.Generic
Imports System.IO
Imports System.Text

''' <summary>スナップショット内ファイル1件の健全性チェック結果 (hub344)。</summary>
Public Class SnapshotHealthFileResult
    Public Property RelativePath As String = ""
    Public Property Exists As Boolean
    Public Property Readable As Boolean
    Public Property SizeMatches As Boolean
    Public Property HashMatches As Boolean
    Public Property ErrorMessage As String = ""

    Public ReadOnly Property IsHealthy As Boolean
        Get
            Return Exists AndAlso Readable AndAlso SizeMatches AndAlso HashMatches
        End Get
    End Property
End Class

''' <summary>スナップショット全体の健全性チェック結果 (hub344)。</summary>
Public Class SnapshotHealthResult
    Public Property FileCount As Integer
    Public Property HealthyCount As Integer
    Public Property Results As List(Of SnapshotHealthFileResult) = New List(Of SnapshotHealthFileResult)()

    Public ReadOnly Property ErrorFiles As List(Of String)
        Get
            Dim list As New List(Of String)()
            For Each r In Results
                If Not r.IsHealthy Then list.Add(r.RelativePath)
            Next
            Return list
        End Get
    End Property

    Public ReadOnly Property AllHealthy As Boolean
        Get
            Return ErrorFiles.Count = 0
        End Get
    End Property
End Class

''' <summary>
''' 保存済みスナップショットの健全性チェック (hub344)。
''' manifest の各ファイルについて 存在 / 読み取り可否 / サイズ一致 / ハッシュ一致 を
''' 読み取り専用で確認する。現在の設定フォルダにもスナップショット内容にも書き込まない。
''' </summary>
Public Module SnapshotHealthCheck

    Public Function Verify(snapshot As SnapshotInfo) As SnapshotHealthResult
        Dim result As New SnapshotHealthResult()
        If snapshot Is Nothing OrElse snapshot.Manifest Is Nothing Then Return result
        result.FileCount = snapshot.Manifest.Files.Count
        For Each entry In snapshot.Manifest.Files
            Dim item As New SnapshotHealthFileResult With {.RelativePath = entry.RelativePath}
            Dim path = SnapshotStore.SnapshotFilePath(snapshot, entry.RelativePath)
            Try
                item.Exists = File.Exists(path)
                If item.Exists Then
                    Dim bytes = File.ReadAllBytes(path)
                    item.Readable = True
                    item.SizeMatches = (CLng(bytes.Length) = entry.Size)
                    If String.IsNullOrEmpty(entry.Sha256) Then
                        item.HashMatches = True
                    Else
                        item.HashMatches = String.Equals(SnapshotStore.ComputeSha256(path), entry.Sha256,
                                                         StringComparison.OrdinalIgnoreCase)
                    End If
                End If
            Catch ex As Exception
                item.ErrorMessage = ex.Message
            End Try
            If item.IsHealthy Then result.HealthyCount += 1
            result.Results.Add(item)
        Next
        Return result
    End Function

    ''' <summary>結果の要約テキスト (ファイル数・読み取り成功/失敗件数・エラーファイル名だけを出す)。</summary>
    Public Function FormatSummary(snapshot As SnapshotInfo, result As SnapshotHealthResult) As String
        Dim sb As New StringBuilder()
        sb.AppendLine("健全性チェック (読み取り専用): " & snapshot.DisplayName)
        sb.AppendLine("ファイル数: " & result.FileCount.ToString())
        sb.AppendLine("読み取り成功: " & result.HealthyCount.ToString() & "件 / 失敗: " & result.ErrorFiles.Count.ToString() & "件")
        If result.ErrorFiles.Count = 0 Then
            sb.AppendLine("エラーファイル: なし")
        Else
            sb.AppendLine("エラーファイル:")
            For Each item In result.Results
                If Not item.IsHealthy Then
                    Dim reasons As New List(Of String)()
                    If Not item.Exists Then reasons.Add("ファイルがありません")
                    If item.Exists AndAlso Not item.Readable Then reasons.Add("読み取れません")
                    If item.Readable AndAlso Not item.SizeMatches Then reasons.Add("サイズ不一致")
                    If item.Readable AndAlso Not item.HashMatches Then reasons.Add("ハッシュ不一致")
                    If Not String.IsNullOrEmpty(item.ErrorMessage) Then reasons.Add(item.ErrorMessage)
                    sb.AppendLine("  - " & item.RelativePath & " (" & String.Join(", ", reasons) & ")")
                End If
            Next
        End If
        Return sb.ToString()
    End Function

End Module

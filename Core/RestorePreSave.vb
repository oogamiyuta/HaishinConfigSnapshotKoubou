''' <summary>復元前に現在の設定を自動保存する。復元処理はこの保存が成功してから行う。</summary>
Public Module RestorePreSave
    ''' <summary>復元対象の日時とラベルを含む一覧表示用の名前を作る。</summary>
    Public Function BuildPreRestoreLabel(restoringSnapshot As SnapshotInfo, Optional at As DateTime = Nothing) As String
        If restoringSnapshot Is Nothing Then Throw New ArgumentNullException(NameOf(restoringSnapshot))
        If restoringSnapshot.Manifest Is Nothing Then Throw New ArgumentException("復元対象のマニフェストがありません。", NameOf(restoringSnapshot))
        Dim createdAt = If(restoringSnapshot.Manifest.CreatedAt, "")
        If String.IsNullOrWhiteSpace(createdAt) Then
            createdAt = If(at = Nothing, DateTime.Now, at).ToString("yyyy-MM-dd HH:mm:ss")
        End If
        Dim prefix = "復元前自動保存_" & createdAt & "_"
        If prefix.Length > 39 Then prefix = prefix.Substring(0, 39)
        Dim targetLabel = If(restoringSnapshot.Manifest.Label, "")
        If targetLabel.Length > 40 - prefix.Length Then targetLabel = targetLabel.Substring(0, 40 - prefix.Length)
        Return prefix & targetLabel
    End Function

    ''' <summary>復元対象には触れず、現在の対象フォルダを先に保存する。</summary>
    Public Function CreatePreRestoreSnapshot(targetDir As String, storeRoot As String, restoringSnapshot As SnapshotInfo,
                                             Optional obsInstallDir As String = Nothing) As SnapshotInfo
        Dim label = BuildPreRestoreLabel(restoringSnapshot)
        Dim memo = "復元前の自動保存。復元対象: " & restoringSnapshot.Manifest.Label & " (" & restoringSnapshot.Manifest.CreatedAt & ")"
        Return SnapshotStore.CreateSnapshot(targetDir, storeRoot, label, False, memo, obsInstallDir)
    End Function
End Module

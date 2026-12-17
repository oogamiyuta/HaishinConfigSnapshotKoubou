Imports System.Collections.Generic

Public Enum DiffKind
    Same
    Changed
    AddedInCurrent
    OnlyInSnapshot
End Enum

Public Class SnapshotFileEntry
    Public Property RelativePath As String = ""
    Public Property Size As Long
    Public Property Sha256 As String = ""
    Public Property LastWriteTimeUtc As String = ""
End Class

Public Class SnapshotManifest
    Public Property Label As String = ""
    Public Property CreatedAt As String = ""
    Public Property TargetName As String = ""
    Public Property Files As List(Of SnapshotFileEntry) = New List(Of SnapshotFileEntry)()
    Public Property Skipped As List(Of String) = New List(Of String)()
End Class

Public Class SnapshotInfo
    Public Property FolderPath As String = ""
    Public Property Manifest As SnapshotManifest = New SnapshotManifest()
    Public ReadOnly Property DisplayName As String
        Get
            Return Manifest.CreatedAt & "  " & Manifest.Label & "  (" & Manifest.Files.Count.ToString() & "ファイル)"
        End Get
    End Property
End Class

Public Class DiffEntry
    Public Property RelativePath As String = ""
    Public Property Kind As DiffKind
    Public Property SnapshotSize As Long = -1
    Public Property CurrentSize As Long = -1
    Public ReadOnly Property KindText As String
        Get
            Select Case Kind
                Case DiffKind.Same : Return "同一"
                Case DiffKind.Changed : Return "変更"
                Case DiffKind.AddedInCurrent : Return "追加(現在のみ)"
                Case Else : Return "削除(保存時のみ)"
            End Select
        End Get
    End Property
End Class

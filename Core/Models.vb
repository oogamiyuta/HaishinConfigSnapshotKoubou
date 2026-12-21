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

''' <summary>スナップショット作成時点の配信環境情報(OBS・プラグイン・ゲームのバージョン)。旧形式manifestでは空になる。</summary>
Public Class SnapshotEnvironment
    Public Property ObsVersion As String = ""
    Public Property SceneCollection As String = ""
    Public Property GameName As String = ""
    Public Property GameVersion As String = ""
    Public Property Plugins As List(Of String) = New List(Of String)()
    Public ReadOnly Property HasAny As Boolean
        Get
            Return Not String.IsNullOrWhiteSpace(ObsVersion) OrElse Not String.IsNullOrWhiteSpace(SceneCollection) OrElse
                   Not String.IsNullOrWhiteSpace(GameName) OrElse Not String.IsNullOrWhiteSpace(GameVersion) OrElse
                   (Plugins IsNot Nothing AndAlso Plugins.Count > 0)
        End Get
    End Property
End Class

Public Class SnapshotManifest
    Public Property Label As String = ""
    Public Property CreatedAt As String = ""
    Public Property TargetName As String = ""
    ''' <summary>正常に配信できた基準スナップショットかどうか。</summary>
    Public Property IsBaseline As Boolean
    ''' <summary>基準メモ(配信名や日付など)。</summary>
    Public Property Memo As String = ""
    ''' <summary>配信タイトル(検索・絞り込み用)。旧形式manifestでは空になる。</summary>
    Public Property StreamTitle As String = ""
    ''' <summary>タグ(検索・絞り込み用)。旧形式manifestでは空になる。</summary>
    Public Property Tags As List(Of String) = New List(Of String)()
    Public Property Environment As SnapshotEnvironment = New SnapshotEnvironment()
    Public Property Files As List(Of SnapshotFileEntry) = New List(Of SnapshotFileEntry)()
    Public Property Skipped As List(Of String) = New List(Of String)()
End Class

Public Class SnapshotInfo
    Public Property FolderPath As String = ""
    Public Property Manifest As SnapshotManifest = New SnapshotManifest()
    Public ReadOnly Property DisplayName As String
        Get
            Dim text = If(Manifest.IsBaseline, "[基準] ", "") & Manifest.CreatedAt & "  " & Manifest.Label &
                       "  (" & Manifest.Files.Count.ToString() & "ファイル)"
            If Manifest.Environment IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(Manifest.Environment.ObsVersion) Then text &= "  OBS: " & Manifest.Environment.ObsVersion.Trim()
            If Not String.IsNullOrWhiteSpace(Manifest.StreamTitle) Then text &= "  配信: " & Manifest.StreamTitle.Trim()
            If Manifest.Tags IsNot Nothing AndAlso Manifest.Tags.Count > 0 Then text &= "  タグ: " & String.Join(", ", Manifest.Tags)
            If Not String.IsNullOrWhiteSpace(Manifest.Memo) Then text &= "  メモ: " & Manifest.Memo.Trim()
            Return text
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

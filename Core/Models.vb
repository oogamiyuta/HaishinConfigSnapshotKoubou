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
    ''' <summary>正常に配信できた基準スナップショットかどうか。</summary>
    Public Property IsBaseline As Boolean
    ''' <summary>基準メモ(配信名や日付など)。</summary>
    Public Property Memo As String = ""
    Public Property Files As List(Of SnapshotFileEntry) = New List(Of SnapshotFileEntry)()
    Public Property Skipped As List(Of String) = New List(Of String)()
    ''' <summary>作成時点の環境情報(#469)。旧形式のmanifestでは Nothing。</summary>
    Public Property Environment As EnvironmentManifest
End Class

Public Class SnapshotInfo
    Public Property FolderPath As String = ""
    Public Property Manifest As SnapshotManifest = New SnapshotManifest()
    Public ReadOnly Property DisplayName As String
        Get
            Dim text = If(Manifest.IsBaseline, "[基準] ", "") & Manifest.CreatedAt & "  " & Manifest.Label &
                       "  (" & Manifest.Files.Count.ToString() & "ファイル)"
            If Not String.IsNullOrWhiteSpace(Manifest.Memo) Then text &= "  メモ: " & Manifest.Memo.Trim()
            Return text
        End Get
    End Property
End Class

''' <summary>プラグイン1件の名前と版数(#469 環境マニフェスト用)。</summary>
Public Class PluginVersionInfo
    Public Property Name As String = ""
    Public Property Version As String = ""
    ''' <summary>取得元(設定フォルダ / OBSインストール など)。</summary>
    Public Property Source As String = ""
End Class

''' <summary>ゲーム1件の版数情報(.acf の buildid や version.txt から取得)。</summary>
Public Class GameVersionInfo
    Public Property Name As String = ""
    Public Property Version As String = ""
    Public Property BuildId As String = ""
    ''' <summary>取得元ファイル名(version.txt / appmanifest_*.acf など)。</summary>
    Public Property SourceFile As String = ""
End Class

''' <summary>
''' スナップショット作成時点の環境情報(#469)。
''' OBS本体の版数、プラグイン名と版数、ゲームの版数を記録し、
''' 別PCで再現する時に「版数が違う」ことに気付けるようにする。
''' 名前と版数だけを記録し、設定値や秘密情報は含めない。
''' </summary>
Public Class EnvironmentManifest
    Public Property CapturedAt As String = ""
    Public Property ObsVersion As String = ""
    Public Property ObsInstallDir As String = ""
    Public Property Plugins As List(Of PluginVersionInfo) = New List(Of PluginVersionInfo)()
    Public Property Games As List(Of GameVersionInfo) = New List(Of GameVersionInfo)()
    Public Property Notes As List(Of String) = New List(Of String)()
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

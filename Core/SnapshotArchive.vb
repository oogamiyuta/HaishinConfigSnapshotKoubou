Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Security.Cryptography
Imports System.Text.Json

''' <summary>
''' スナップショットのZIP書き出し/取り込み。
''' ZIP形式: ルートに archive-manifest.json(形式名/版数/保存日時/ラベル/対象名/
''' ファイル一覧(相対パス・サイズ・SHA-256))、実ファイルは files/ 以下に格納する。
''' 取り込みは必ずプレビュー(新規/同一/競合/破損の判定)を作ってから行い、
''' プレビュー自体は対象フォルダへ一切書き込まない。
''' 競合ファイルは上書き許可が明示されない限り上書きしない(黙って上書きしない)。
''' </summary>
Public Module SnapshotArchive
    Public Const ArchiveFormatName As String = "HaishinConfigSnapshotArchive"
    Public Const ArchiveFormatVersion As Integer = 1
    Public Const ArchiveManifestEntryName As String = "archive-manifest.json"
    Public Const ArchiveFilesPrefix As String = "files/"

    ''' <summary>ZIP内マニフェスト(書き出し形式の定義)。</summary>
    Public Class ArchiveManifest
        Public Property Format As String = ArchiveFormatName
        Public Property FormatVersion As Integer = ArchiveFormatVersion
        Public Property AppVersion As String = ""
        Public Property Label As String = ""
        Public Property CreatedAt As String = ""
        Public Property ExportedAt As String = ""
        Public Property TargetName As String = ""
        Public Property IsBaseline As Boolean
        Public Property Memo As String = ""
        Public Property Files As List(Of SnapshotFileEntry) = New List(Of SnapshotFileEntry)()
        Public Property Skipped As List(Of String) = New List(Of String)()
        ''' <summary>作成時点の環境情報(#469)。旧形式のZIPでは Nothing。</summary>
        Public Property Environment As EnvironmentManifest
    End Class

    Public Enum ImportItemStatus
        ''' <summary>対象に無いので新規追加される。</summary>
        NewFile
        ''' <summary>対象に同じ内容(ハッシュ一致)が既にある。</summary>
        Same
        ''' <summary>対象に異なる内容の同名ファイルがある(競合)。</summary>
        Conflict
        ''' <summary>ZIP内の実データがマニフェストのハッシュ/サイズと合わない、またはパスが不正。</summary>
        Corrupt
    End Enum

    Public Class ImportPreviewItem
        Public Property RelativePath As String = ""
        Public Property Size As Long
        Public Property Sha256 As String = ""
        Public Property Status As ImportItemStatus
        Public ReadOnly Property StatusText As String
            Get
                Select Case Status
                    Case ImportItemStatus.NewFile : Return "新規"
                    Case ImportItemStatus.Same : Return "同一(変更なし)"
                    Case ImportItemStatus.Conflict : Return "競合(対象に別の内容あり)"
                    Case Else : Return "破損/不正(取り込めません)"
                End Select
            End Get
        End Property
    End Class

    Public Class ImportPreview
        Public Property ZipPath As String = ""
        Public Property TargetDir As String = ""
        Public Property Manifest As ArchiveManifest = New ArchiveManifest()
        Public Property Items As List(Of ImportPreviewItem) = New List(Of ImportPreviewItem)()
        Public ReadOnly Property NewCount As Integer
            Get
                Return Items.Where(Function(i) i.Status = ImportItemStatus.NewFile).Count()
            End Get
        End Property
        Public ReadOnly Property SameCount As Integer
            Get
                Return Items.Where(Function(i) i.Status = ImportItemStatus.Same).Count()
            End Get
        End Property
        Public ReadOnly Property ConflictCount As Integer
            Get
                Return Items.Where(Function(i) i.Status = ImportItemStatus.Conflict).Count()
            End Get
        End Property
        Public ReadOnly Property CorruptCount As Integer
            Get
                Return Items.Where(Function(i) i.Status = ImportItemStatus.Corrupt).Count()
            End Get
        End Property
    End Class

    Public Class ImportApplyResult
        Public Property Written As Integer
        Public Property SkippedSame As Integer
        Public Property SkippedConflicts As Integer
    End Class

    Private Function ToArchiveEntryName(relativePath As String) As String
        Return ArchiveFilesPrefix & relativePath.Replace("\"c, "/"c)
    End Function

    Private Function IsSafeRelativePath(relativePath As String) As Boolean
        If String.IsNullOrWhiteSpace(relativePath) Then Return False
        If Path.IsPathRooted(relativePath) Then Return False
        Dim normalized = relativePath.Replace("/"c, "\"c)
        For Each part In normalized.Split("\"c)
            If part = ".." Then Return False
        Next
        Return True
    End Function

    Private Function ComputeSha256(stream As Stream) As String
        Using sha = SHA256.Create()
            Return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant()
        End Using
    End Function

    ''' <summary>スナップショットをZIPへ書き出す。マニフェストにはファイル一覧・保存日時・SHA-256を含める。</summary>
    Public Function ExportSnapshot(snapshot As SnapshotInfo, zipPath As String) As ArchiveManifest
        If snapshot Is Nothing Then Throw New ArgumentNullException(NameOf(snapshot))
        If Not File.Exists(Path.Combine(snapshot.FolderPath, "manifest.json")) Then
            Throw New FileNotFoundException("スナップショットのmanifest.jsonが見つかりません。", snapshot.FolderPath)
        End If
        Dim manifest As New ArchiveManifest With {
            .AppVersion = GetType(SnapshotArchive).Assembly.GetName().Version?.ToString(),
            .Label = snapshot.Manifest.Label,
            .CreatedAt = snapshot.Manifest.CreatedAt,
            .ExportedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            .TargetName = snapshot.Manifest.TargetName,
            .IsBaseline = snapshot.Manifest.IsBaseline,
            .Memo = snapshot.Manifest.Memo,
            .Skipped = New List(Of String)(snapshot.Manifest.Skipped),
            .Environment = snapshot.Manifest.Environment
        }
        For Each entry In snapshot.Manifest.Files
            Dim sourcePath = SnapshotStore.SnapshotFilePath(snapshot, entry.RelativePath)
            If Not File.Exists(sourcePath) Then
                Throw New FileNotFoundException("スナップショット内のファイルが見つかりません: " & entry.RelativePath, sourcePath)
            End If
            ' 書き出し時点の実データでハッシュを再計算し、マニフェストと食い違えば書き出さない
            Dim actualHash = SnapshotStore.ComputeSha256(sourcePath)
            If Not String.IsNullOrEmpty(entry.Sha256) AndAlso
               Not actualHash.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase) Then
                Throw New InvalidDataException("ハッシュが一致しないため書き出しを中止しました: " & entry.RelativePath)
            End If
            manifest.Files.Add(New SnapshotFileEntry With {
                .RelativePath = entry.RelativePath,
                .Size = New FileInfo(sourcePath).Length,
                .Sha256 = actualHash,
                .LastWriteTimeUtc = entry.LastWriteTimeUtc
            })
        Next

        Dim dir = Path.GetDirectoryName(Path.GetFullPath(zipPath))
        If Not String.IsNullOrEmpty(dir) Then Directory.CreateDirectory(dir)
        Dim tempPath = zipPath & ".tmp"
        If File.Exists(tempPath) Then File.Delete(tempPath)
        Try
            Using stream As New FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)
                Using archive As New ZipArchive(stream, ZipArchiveMode.Create)
                    Dim manifestEntry = archive.CreateEntry(ArchiveManifestEntryName, CompressionLevel.Optimal)
                    Using entryStream = manifestEntry.Open()
                        Dim json = JsonSerializer.Serialize(manifest, New JsonSerializerOptions With {.WriteIndented = True})
                        Dim bytes = New Text.UTF8Encoding(False).GetBytes(json)
                        entryStream.Write(bytes, 0, bytes.Length)
                    End Using
                    If manifest.Environment IsNot Nothing Then
                        Dim envEntry = archive.CreateEntry("environment.json", CompressionLevel.Optimal)
                        Using envStream = envEntry.Open()
                            Dim envJson = JsonSerializer.Serialize(manifest.Environment, New JsonSerializerOptions With {.WriteIndented = True})
                            Dim envBytes = New Text.UTF8Encoding(False).GetBytes(envJson)
                            envStream.Write(envBytes, 0, envBytes.Length)
                        End Using
                    End If
                    For Each entry In manifest.Files
                        Dim zipEntry = archive.CreateEntry(ToArchiveEntryName(entry.RelativePath), CompressionLevel.Optimal)
                        Using entryStream = zipEntry.Open()
                            Using source = File.OpenRead(SnapshotStore.SnapshotFilePath(snapshot, entry.RelativePath))
                                source.CopyTo(entryStream)
                            End Using
                        End Using
                    Next
                End Using
            End Using
            File.Move(tempPath, zipPath, True)
        Catch
            If File.Exists(tempPath) Then File.Delete(tempPath)
            Throw
        End Try
        Return manifest
    End Function

    ''' <summary>ZIP内のマニフェストだけを読む(取り込み可否の事前確認用)。</summary>
    Public Function ReadArchiveManifest(zipPath As String) As ArchiveManifest
        If Not File.Exists(zipPath) Then Throw New FileNotFoundException("ZIPファイルが見つかりません。", zipPath)
        Using archive = ZipFile.OpenRead(zipPath)
            Dim entry = archive.GetEntry(ArchiveManifestEntryName)
            If entry Is Nothing Then
                Throw New InvalidDataException("このZIPには " & ArchiveManifestEntryName & " がありません。本アプリで書き出したZIPを選んでください。")
            End If
            Using stream = entry.Open()
                Dim manifest = JsonSerializer.Deserialize(Of ArchiveManifest)(stream)
                If manifest Is Nothing Then Throw New InvalidDataException("マニフェストを読み取れませんでした。")
                If Not String.Equals(manifest.Format, ArchiveFormatName, StringComparison.Ordinal) Then
                    Throw New InvalidDataException("対応していないZIP形式です: " & manifest.Format)
                End If
                If manifest.FormatVersion > ArchiveFormatVersion Then
                    Throw New InvalidDataException("新しい形式のZIPです(形式版数 " & manifest.FormatVersion.ToString() & ")。アプリを更新してください。")
                End If
                Return manifest
            End Using
        End Using
    End Function

    ''' <summary>
    ''' 取り込みプレビューを作る。ZIP内のハッシュ検証と、対象フォルダとの比較
    ''' (新規/同一/競合)だけを行い、対象フォルダへは一切書き込まない。
    ''' </summary>
    Public Function BuildImportPreview(zipPath As String, targetDir As String) As ImportPreview
        Dim manifest = ReadArchiveManifest(zipPath)
        Dim preview As New ImportPreview With {.ZipPath = zipPath, .TargetDir = targetDir, .Manifest = manifest}
        Using archive = ZipFile.OpenRead(zipPath)
            For Each fileEntry In manifest.Files
                Dim item As New ImportPreviewItem With {
                    .RelativePath = fileEntry.RelativePath, .Size = fileEntry.Size, .Sha256 = fileEntry.Sha256}
                If Not IsSafeRelativePath(fileEntry.RelativePath) Then
                    item.Status = ImportItemStatus.Corrupt
                    preview.Items.Add(item)
                    Continue For
                End If
                Dim zipEntry = archive.GetEntry(ToArchiveEntryName(fileEntry.RelativePath))
                If zipEntry Is Nothing OrElse zipEntry.Length <> fileEntry.Size Then
                    item.Status = ImportItemStatus.Corrupt
                    preview.Items.Add(item)
                    Continue For
                End If
                Dim actualHash As String
                Using stream = zipEntry.Open()
                    actualHash = ComputeSha256(stream)
                End Using
                If Not actualHash.Equals(fileEntry.Sha256, StringComparison.OrdinalIgnoreCase) Then
                    item.Status = ImportItemStatus.Corrupt
                    preview.Items.Add(item)
                    Continue For
                End If
                Dim destPath = Path.Combine(targetDir, fileEntry.RelativePath)
                If Not File.Exists(destPath) Then
                    item.Status = ImportItemStatus.NewFile
                ElseIf SnapshotStore.ComputeSha256(destPath).Equals(fileEntry.Sha256, StringComparison.OrdinalIgnoreCase) Then
                    item.Status = ImportItemStatus.Same
                Else
                    item.Status = ImportItemStatus.Conflict
                End If
                preview.Items.Add(item)
            Next
        End Using
        Return preview
    End Function

    ''' <summary>
    ''' プレビューに基づいて取り込む。破損項目があれば全体を中止する。
    ''' 競合は overwriteConflicts=True が明示された場合だけ上書きし、
    ''' False の場合は競合ファイルを触らずに飛ばす(黙って上書きしない)。
    ''' </summary>
    Public Function ApplyImport(preview As ImportPreview, overwriteConflicts As Boolean) As ImportApplyResult
        If preview Is Nothing Then Throw New ArgumentNullException(NameOf(preview))
        If preview.CorruptCount > 0 Then
            Throw New InvalidDataException("破損/不正なファイルが " & preview.CorruptCount.ToString() &
                                           "件あるため、取り込みを中止しました。対象フォルダは変更していません。")
        End If
        Dim result As New ImportApplyResult()
        Directory.CreateDirectory(preview.TargetDir)
        Using archive = ZipFile.OpenRead(preview.ZipPath)
            For Each item In preview.Items
                Select Case item.Status
                    Case ImportItemStatus.Same
                        result.SkippedSame += 1
                    Case ImportItemStatus.Conflict
                        If Not overwriteConflicts Then
                            result.SkippedConflicts += 1
                            Continue For
                        End If
                        WriteEntry(archive, item, preview.TargetDir)
                        result.Written += 1
                    Case ImportItemStatus.NewFile
                        WriteEntry(archive, item, preview.TargetDir)
                        result.Written += 1
                End Select
            Next
        End Using
        Return result
    End Function

    Private Sub WriteEntry(archive As ZipArchive, item As ImportPreviewItem, targetDir As String)
        Dim zipEntry = archive.GetEntry(ToArchiveEntryName(item.RelativePath))
        If zipEntry Is Nothing Then Throw New InvalidDataException("ZIP内にファイルがありません: " & item.RelativePath)
        Dim destPath = Path.GetFullPath(Path.Combine(targetDir, item.RelativePath))
        Dim rootFull = Path.GetFullPath(targetDir)
        If Not destPath.StartsWith(rootFull.TrimEnd(Path.DirectorySeparatorChar) & Path.DirectorySeparatorChar,
                                   StringComparison.OrdinalIgnoreCase) Then
            Throw New InvalidDataException("対象フォルダの外への書き込みになるパスです: " & item.RelativePath)
        End If
        Directory.CreateDirectory(Path.GetDirectoryName(destPath))
        Dim tempPath = destPath & ".import-tmp"
        Using stream = zipEntry.Open()
            Using outStream As New FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None)
                stream.CopyTo(outStream)
            End Using
        End Using
        If Not SnapshotStore.ComputeSha256(tempPath).Equals(item.Sha256, StringComparison.OrdinalIgnoreCase) Then
            File.Delete(tempPath)
            Throw New InvalidDataException("書き込み後のハッシュが一致しませんでした: " & item.RelativePath)
        End If
        File.Move(tempPath, destPath, True)
    End Sub
End Module

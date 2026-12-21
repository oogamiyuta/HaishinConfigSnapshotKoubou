Imports System.Collections.Generic
Imports System.IO
Imports System.Diagnostics
Imports System.Security.Cryptography
Imports System.Text.Json

''' <summary>
''' 設定フォルダを日付付きで丸ごとコピー保存する(スナップショット)。
''' 保存先: 保存ルート\yyyyMMdd-HHmmss_ラベル\manifest.json + files\相対パス
''' 元フォルダは一切変更しない。キャッシュフォルダと .log は対象外。
''' </summary>
Public Module SnapshotStore
    Private ReadOnly ExcludedDirNames As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "cache", "Cache", "GPUCache", "Code Cache", "logs", "log", "crashes", "updates"
    }
    Private ReadOnly TextExtensions As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        ".json", ".ini", ".cfg", ".config", ".txt", ".xml", ".yaml", ".yml", ".toml", ".properties", ".conf", ".lua", ".css", ".html", ".md", ".csv", ".reg", ".inf", ".bat", ".ps1", ".vdf", ".acf", ".sav.txt"
    }

    Public Function IsTextFile(filePath As String) As Boolean
        Return TextExtensions.Contains(Path.GetExtension(filePath))
    End Function

    Public Function ComputeSha256(filePath As String) As String
        Using stream = File.OpenRead(filePath)
            Using sha = SHA256.Create()
                Return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant()
            End Using
        End Using
    End Function

    ''' <summary>対象フォルダを走査して相対パス一覧を返す(除外ルール適用済み)。</summary>
    Public Function EnumerateTargetFiles(targetDir As String, Optional skipped As List(Of String) = Nothing) As List(Of String)
        Dim result As New List(Of String)()
        If Not Directory.Exists(targetDir) Then Return result
        Dim stack As New Stack(Of String)()
        stack.Push(targetDir)
        While stack.Count > 0
            Dim dir = stack.Pop()
            Try
                For Each subDir In Directory.GetDirectories(dir)
                    Dim name = Path.GetFileName(subDir)
                    If ExcludedDirNames.Contains(name) Then
                        If skipped IsNot Nothing Then skipped.Add(Relative(targetDir, subDir) & "\ (キャッシュ/ログのため対象外)")
                    Else
                        stack.Push(subDir)
                    End If
                Next
                For Each filePath In Directory.GetFiles(dir)
                    If Path.GetExtension(filePath).Equals(".log", StringComparison.OrdinalIgnoreCase) Then
                        If skipped IsNot Nothing Then skipped.Add(Relative(targetDir, filePath) & " (ログのため対象外)")
                    Else
                        result.Add(filePath)
                    End If
                Next
            Catch ex As Exception
                If skipped IsNot Nothing Then skipped.Add(Relative(targetDir, dir) & " (読み取り不可: " & ex.GetType().Name & ")")
            End Try
        End While
        result.Sort(StringComparer.OrdinalIgnoreCase)
        Return result
    End Function

    Public Function Relative(baseDir As String, fullPath As String) As String
        Return Path.GetRelativePath(Path.GetFullPath(baseDir), Path.GetFullPath(fullPath))
    End Function

    Public Function SanitizeLabel(label As String) As String
        If String.IsNullOrWhiteSpace(label) Then Return "snapshot"
        Dim invalid = Path.GetInvalidFileNameChars()
        Dim chars = label.Trim().Select(Function(c) If(invalid.Contains(c) OrElse c = " "c, "_"c, c)).ToArray()
        Dim cleaned = New String(chars)
        If cleaned.Length > 40 Then cleaned = cleaned.Substring(0, 40)
        Return If(cleaned = "", "snapshot", cleaned)
    End Function

    ''' <summary>スナップショットを作成する。元フォルダは変更しない。</summary>
    Public Function CreateSnapshot(targetDir As String, storeRoot As String, label As String,
                                   Optional isBaseline As Boolean = False,
                                   Optional memo As String = "",
                                   Optional obsVersion As String = "",
                                   Optional sceneCollection As String = "",
                                   Optional gameExePath As String = "",
                                   Optional pluginsText As String = "") As SnapshotInfo
        If Not Directory.Exists(targetDir) Then
            Throw New DirectoryNotFoundException("対象フォルダが見つかりません: " & targetDir)
        End If
        Directory.CreateDirectory(storeRoot)
        Dim now = DateTime.Now
        Dim baseName = now.ToString("yyyyMMdd-HHmmss") & "_" & SanitizeLabel(label)
        Dim folder = Path.Combine(storeRoot, baseName)
        Dim suffix = 1
        While Directory.Exists(folder)
            suffix += 1
            folder = Path.Combine(storeRoot, baseName & "-" & suffix.ToString())
        End While
        Dim filesRoot = Path.Combine(folder, "files")
        Directory.CreateDirectory(filesRoot)

        Dim manifest As New SnapshotManifest With {
            .Label = If(String.IsNullOrWhiteSpace(label), "snapshot", label.Trim()),
            .CreatedAt = now.ToString("yyyy-MM-dd HH:mm:ss"),
            .TargetName = New DirectoryInfo(targetDir).Name,
            .IsBaseline = isBaseline,
            .Memo = If(memo, "").Trim(),
            .Environment = BuildEnvironment(obsVersion, sceneCollection, gameExePath, pluginsText)
        }
        Dim skipped As New List(Of String)()
        For Each filePath In EnumerateTargetFiles(targetDir, skipped)
            Dim rel = Relative(targetDir, filePath)
            Try
                Dim dest = Path.Combine(filesRoot, rel)
                Directory.CreateDirectory(Path.GetDirectoryName(dest))
                File.Copy(filePath, dest, False)
                Dim info As New FileInfo(dest)
                manifest.Files.Add(New SnapshotFileEntry With {
                    .RelativePath = rel,
                    .Size = info.Length,
                    .Sha256 = ComputeSha256(dest),
                    .LastWriteTimeUtc = File.GetLastWriteTimeUtc(filePath).ToString("o")
                })
            Catch ex As Exception
                skipped.Add(rel & " (コピー不可: " & ex.GetType().Name & ")")
            End Try
        Next
        manifest.Skipped = skipped
        SaveManifest(folder, manifest)
        SaveEnvironmentText(folder, manifest)
        Return New SnapshotInfo With {.FolderPath = folder, .Manifest = manifest}
    End Function

    ''' <summary>実行ファイルのファイルバージョンを取得する(取れなければ空)。</summary>
    Public Function GetFileVersion(filePath As String) As String
        If String.IsNullOrWhiteSpace(filePath) OrElse Not File.Exists(filePath) Then Return ""
        Try
            Dim info = FileVersionInfo.GetVersionInfo(filePath)
            Return If(info.FileVersion, "").Trim()
        Catch
            Return ""
        End Try
    End Function

    ''' <summary>環境情報を組み立てる。ゲーム実行ファイルがあれば名前とバージョンを自動取得する。</summary>
    Public Function BuildEnvironment(obsVersion As String, sceneCollection As String, gameExePath As String,
                                     Optional pluginsText As String = "") As SnapshotEnvironment
        Dim env As New SnapshotEnvironment With {
            .ObsVersion = If(obsVersion, "").Trim(),
            .SceneCollection = If(sceneCollection, "").Trim(),
            .Plugins = ParseTags(pluginsText)
        }
        If Not String.IsNullOrWhiteSpace(gameExePath) AndAlso File.Exists(gameExePath) Then
            env.GameName = Path.GetFileNameWithoutExtension(gameExePath)
            env.GameVersion = GetFileVersion(gameExePath)
        End If
        Return env
    End Function

    ''' <summary>環境情報を人が読めるテキスト形式(environment.txt用)にする。</summary>
    Public Function FormatEnvironmentText(env As SnapshotEnvironment) As String
        Dim lines As New List(Of String)()
        If env Is Nothing Then Return ""
        If Not String.IsNullOrWhiteSpace(env.ObsVersion) Then lines.Add("OBSバージョン: " & env.ObsVersion.Trim())
        If Not String.IsNullOrWhiteSpace(env.SceneCollection) Then lines.Add("シーンコレクション: " & env.SceneCollection.Trim())
        If Not String.IsNullOrWhiteSpace(env.GameName) Then
            Dim gameLine = "ゲーム: " & env.GameName.Trim()
            If Not String.IsNullOrWhiteSpace(env.GameVersion) Then gameLine &= " (" & env.GameVersion.Trim() & ")"
            lines.Add(gameLine)
        End If
        If env.Plugins IsNot Nothing Then
            For Each plugin In env.Plugins
                lines.Add("プラグイン: " & plugin)
            Next
        End If
        Return String.Join(vbCrLf, lines)
    End Function

    ''' <summary>環境情報があれば environment.txt としてスナップショットへ書き出す。</summary>
    Public Sub SaveEnvironmentText(folder As String, manifest As SnapshotManifest)
        If manifest Is Nothing OrElse manifest.Environment Is Nothing OrElse Not manifest.Environment.HasAny Then Return
        File.WriteAllText(Path.Combine(folder, "environment.txt"), FormatEnvironmentText(manifest.Environment), New Text.UTF8Encoding(False))
    End Sub

    ''' <summary>既存スナップショットへ環境情報を付け直して manifest.json と environment.txt へ保存する。</summary>
    Public Function SetEnvironment(snapshot As SnapshotInfo, obsVersion As String, sceneCollection As String, gameExePath As String,
                                   Optional pluginsText As String = "") As SnapshotInfo
        If snapshot Is Nothing Then Throw New ArgumentNullException(NameOf(snapshot))
        snapshot.Manifest.Environment = BuildEnvironment(obsVersion, sceneCollection, gameExePath, pluginsText)
        SaveManifest(snapshot.FolderPath, snapshot.Manifest)
        SaveEnvironmentText(snapshot.FolderPath, snapshot.Manifest)
        Return snapshot
    End Function

    ''' <summary>manifest.json を書き直す(基準マーク・メモ更新用)。</summary>
    Public Sub SaveManifest(folder As String, manifest As SnapshotManifest)
        Dim json = JsonSerializer.Serialize(manifest, New JsonSerializerOptions With {.WriteIndented = True})
        Dim manifestPath = Path.Combine(folder, "manifest.json")
        Dim tempPath = manifestPath & ".tmp"
        File.WriteAllText(tempPath, json, New Text.UTF8Encoding(False))
        File.Move(tempPath, manifestPath, True)
    End Sub

    ''' <summary>
    ''' 既存スナップショットへ基準マークとメモ(配信名や日付など)を付け直して保存する。
    ''' 設定ファイル本体には触れない。
    ''' </summary>
    Public Function SetBaselineAndMemo(snapshot As SnapshotInfo, isBaseline As Boolean, memo As String) As SnapshotInfo
        If snapshot Is Nothing Then Throw New ArgumentNullException(NameOf(snapshot))
        snapshot.Manifest.IsBaseline = isBaseline
        snapshot.Manifest.Memo = If(memo, "").Trim()
        SaveManifest(snapshot.FolderPath, snapshot.Manifest)
        Return snapshot
    End Function

    ''' <summary>タグ文字列(カンマ・読点・空白区切り)を正規化し、重複を取り除く。</summary>
    Public Function ParseTags(text As String) As List(Of String)
        Dim result As New List(Of String)()
        If String.IsNullOrWhiteSpace(text) Then Return result
        Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each part In text.Split(New Char() {","c, "、"c, "，"c, ";"c, "；"c, " "c, "　"c, "/"c}, StringSplitOptions.RemoveEmptyEntries)
            Dim tag = part.Trim()
            If tag <> "" AndAlso seen.Add(tag) Then result.Add(tag)
        Next
        Return result
    End Function

    Public Function TagsToText(tags As List(Of String)) As String
        If tags Is Nothing Then Return ""
        Return String.Join(", ", tags)
    End Function

    ''' <summary>既存スナップショットへ配信タイトル・タグ・メモを付け直して manifest.json へ保存する。設定ファイル本体には触れない。</summary>
    Public Function SetSnapshotMeta(snapshot As SnapshotInfo, streamTitle As String, tagsText As String, memo As String) As SnapshotInfo
        If snapshot Is Nothing Then Throw New ArgumentNullException(NameOf(snapshot))
        snapshot.Manifest.StreamTitle = If(streamTitle, "").Trim()
        snapshot.Manifest.Tags = ParseTags(tagsText)
        snapshot.Manifest.Memo = If(memo, "").Trim()
        SaveManifest(snapshot.FolderPath, snapshot.Manifest)
        Return snapshot
    End Function

    ''' <summary>キーワードがラベル・配信タイトル・メモ・対象名・タグのいずれかに含まれるか(空なら常に一致)。</summary>
    Public Function MatchesKeyword(snapshot As SnapshotInfo, keyword As String) As Boolean
        If String.IsNullOrWhiteSpace(keyword) Then Return True
        If snapshot Is Nothing OrElse snapshot.Manifest Is Nothing Then Return False
        Dim m = snapshot.Manifest
        Dim haystack = String.Join(" ", New String() {m.Label, m.StreamTitle, m.Memo, m.TargetName, TagsToText(m.Tags), m.CreatedAt})
        Return haystack.IndexOf(keyword.Trim(), StringComparison.OrdinalIgnoreCase) >= 0
    End Function

    ''' <summary>タグが一致するか(空なら常に一致)。</summary>
    Public Function MatchesTag(snapshot As SnapshotInfo, tag As String) As Boolean
        If String.IsNullOrWhiteSpace(tag) Then Return True
        If snapshot Is Nothing OrElse snapshot.Manifest Is Nothing OrElse snapshot.Manifest.Tags Is Nothing Then Return False
        Dim wanted = tag.Trim()
        Return snapshot.Manifest.Tags.Any(Function(t) String.Equals(t, wanted, StringComparison.OrdinalIgnoreCase))
    End Function

    ''' <summary>キーワードとタグでスナップショット一覧を絞り込む。</summary>
    Public Function FilterSnapshots(snapshots As List(Of SnapshotInfo), keyword As String, tag As String) As List(Of SnapshotInfo)
        Dim result As New List(Of SnapshotInfo)()
        If snapshots Is Nothing Then Return result
        For Each snap In snapshots
            If MatchesKeyword(snap, keyword) AndAlso MatchesTag(snap, tag) Then result.Add(snap)
        Next
        Return result
    End Function

    ''' <summary>一覧内の全タグを重複なしで集める(絞り込み候補表示用)。</summary>
    Public Function CollectTags(snapshots As List(Of SnapshotInfo)) As List(Of String)
        Dim seen As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        If snapshots IsNot Nothing Then
            For Each snap In snapshots
                If snap IsNot Nothing AndAlso snap.Manifest IsNot Nothing AndAlso snap.Manifest.Tags IsNot Nothing Then
                    For Each tag In snap.Manifest.Tags
                        If Not seen.ContainsKey(tag) Then seen(tag) = tag
                    Next
                End If
            Next
        End If
        Dim result = seen.Values.ToList()
        result.Sort(StringComparer.OrdinalIgnoreCase)
        Return result
    End Function

    Public Function LoadSnapshot(folder As String) As SnapshotInfo
        Dim manifestPath = Path.Combine(folder, "manifest.json")
        If Not File.Exists(manifestPath) Then Return Nothing
        Dim manifest = JsonSerializer.Deserialize(Of SnapshotManifest)(File.ReadAllText(manifestPath, Text.Encoding.UTF8))
        If manifest Is Nothing Then Return Nothing
        Return New SnapshotInfo With {.FolderPath = folder, .Manifest = manifest}
    End Function

    Public Function ListSnapshots(storeRoot As String) As List(Of SnapshotInfo)
        Dim result As New List(Of SnapshotInfo)()
        If Not Directory.Exists(storeRoot) Then Return result
        For Each dirPath In Directory.GetDirectories(storeRoot)
            Try
                Dim snap = LoadSnapshot(dirPath)
                If snap IsNot Nothing Then result.Add(snap)
            Catch
                ' 壊れたmanifestのフォルダは一覧から除く(他が読めなくならないように)
            End Try
        Next
        result.Sort(Function(a, b) String.Compare(b.FolderPath, a.FolderPath, StringComparison.OrdinalIgnoreCase))
        Return result
    End Function

    Public Function SnapshotFilePath(snapshot As SnapshotInfo, relativePath As String) As String
        Return Path.Combine(snapshot.FolderPath, "files", relativePath)
    End Function

    ''' <summary>現在の対象フォルダのファイル一覧(相対パス -> ハッシュ/サイズ)。</summary>
    Public Function ScanCurrent(targetDir As String) As Dictionary(Of String, SnapshotFileEntry)
        Dim map As New Dictionary(Of String, SnapshotFileEntry)(StringComparer.OrdinalIgnoreCase)
        For Each filePath In EnumerateTargetFiles(targetDir)
            Dim rel = Relative(targetDir, filePath)
            Try
                map(rel) = New SnapshotFileEntry With {
                    .RelativePath = rel,
                    .Size = New FileInfo(filePath).Length,
                    .Sha256 = ComputeSha256(filePath)
                }
            Catch
                map(rel) = New SnapshotFileEntry With {.RelativePath = rel, .Size = -1, .Sha256 = ""}
            End Try
        Next
        Return map
    End Function

    Public Function ReadTextSafe(filePath As String) As String
        Dim bytes = File.ReadAllBytes(filePath)
        ' UTF-8 BOM / Shift_JIS の簡易判定
        If bytes.Length >= 3 AndAlso bytes(0) = &HEF AndAlso bytes(1) = &HBB AndAlso bytes(2) = &HBF Then
            Return Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3)
        End If
        Try
            Return New Text.UTF8Encoding(False, True).GetString(bytes)
        Catch
            Return Text.Encoding.GetEncoding(932).GetString(bytes)
        End Try
    End Function
End Module

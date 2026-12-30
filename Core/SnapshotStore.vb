Imports System.Collections.Generic
Imports System.IO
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
                                   Optional obsInstallDir As String = Nothing) As SnapshotInfo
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
            .Environment = EnvironmentCollector.Collect(targetDir, obsInstallDir)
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
        If isBaseline Then ClearOtherBaselines(storeRoot, folder)
        EnvironmentCollector.SaveTo(folder, manifest.Environment)
        Return New SnapshotInfo With {.FolderPath = folder, .Manifest = manifest}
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
        If isBaseline Then ClearOtherBaselines(Path.GetDirectoryName(snapshot.FolderPath), snapshot.FolderPath)
        Return snapshot
    End Function

    ''' <summary>基準スナップショットが無い場合に画面へ出す案内文(hub380)。</summary>
    Public Const NoBaselineMessage As String = "基準スナップショットが設定されていません。正常に配信できたスナップショットを選んで「基準にする」にチェックし、「選択中へ基準/メモ反映」を押してください。"

    ''' <summary>指定した1件以外の基準マークを外す(メモは残す)。基準を常に1件だけにするため(hub380)。</summary>
    Private Sub ClearOtherBaselines(storeRoot As String, keepFolder As String)
        If String.IsNullOrWhiteSpace(storeRoot) Then Return
        For Each other In ListSnapshots(storeRoot)
            If other.Manifest.IsBaseline AndAlso
               Not String.Equals(other.FolderPath, keepFolder, StringComparison.OrdinalIgnoreCase) Then
                other.Manifest.IsBaseline = False
                SaveManifest(other.FolderPath, other.Manifest)
            End If
        Next
    End Sub

    ''' <summary>保存先の中で基準マークが付いたスナップショットを返す。無ければ Nothing(hub380)。</summary>
    Public Function FindBaseline(storeRoot As String) As SnapshotInfo
        For Each snap In ListSnapshots(storeRoot)
            If snap.Manifest.IsBaseline Then Return snap
        Next
        Return Nothing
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
''' <summary>
''' #469: スナップショット作成時点の環境情報(OBS本体・プラグイン・ゲームの版数)を集める。
''' 取得は全て読み取り専用で、実OBS連携(起動・接続)は行わない。
''' 取得に失敗しても例外にせず Notes へ記録して続行する(保存自体を止めない)。
''' 記録するのは名前と版数だけで、設定値や秘密情報は含めない。
''' </summary>
Public Module EnvironmentCollector
    Private Const MaxPlugins As Integer = 200
    Private Const MaxGames As Integer = 50

    ''' <summary>既定のOBSインストール先(Program Files\obs-studio)があれば返す。</summary>
    Public Function DefaultObsInstallDir() As String
        Try
            Dim pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
            If Not String.IsNullOrEmpty(pf) Then
                Dim candidate = Path.Combine(pf, "obs-studio")
                If Directory.Exists(candidate) Then Return candidate
            End If
        Catch
        End Try
        Return ""
    End Function

    ''' <summary>対象フォルダとOBSインストール先から環境情報を集める。失敗しても例外にしない。</summary>
    Public Function Collect(targetDir As String, Optional obsInstallDir As String = Nothing) As EnvironmentManifest
        Dim env As New EnvironmentManifest With {.CapturedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")}
        Try
            Dim installDir = If(Not String.IsNullOrWhiteSpace(obsInstallDir), obsInstallDir, "")
            If String.IsNullOrEmpty(installDir) AndAlso
               File.Exists(Path.Combine(targetDir, "bin", "64bit", "obs64.exe")) Then
                installDir = targetDir
            End If
            If String.IsNullOrEmpty(installDir) Then installDir = DefaultObsInstallDir()
            If Not String.IsNullOrEmpty(installDir) AndAlso Directory.Exists(installDir) Then
                env.ObsInstallDir = installDir
                env.ObsVersion = ReadObsVersion(installDir, env.Notes)
                CollectInstallPlugins(installDir, env)
            Else
                env.Notes.Add("OBSインストール先が見つからないため、OBS本体とプラグインDLLの版数は未記録です")
            End If
            CollectConfigPlugins(targetDir, env)
            CollectGameVersions(targetDir, env)
        Catch ex As Exception
            env.Notes.Add("環境情報の取得で問題がありました: " & ex.GetType().Name)
        End Try
        env.Plugins.Sort(Function(a, b) String.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase))
        Return env
    End Function

    Private Function ReadObsVersion(installDir As String, notes As List(Of String)) As String
        For Each rel In {"bin\64bit\obs64.exe", "bin\32bit\obs32.exe", "obs64.exe"}
            Dim exePath = Path.Combine(installDir, rel)
            If File.Exists(exePath) Then
                Try
                    Dim info = Global.System.Diagnostics.FileVersionInfo.GetVersionInfo(exePath)
                    Dim version = If(Not String.IsNullOrWhiteSpace(info.FileVersion), info.FileVersion, info.ProductVersion)
                    If Not String.IsNullOrWhiteSpace(version) Then Return version.Trim()
                    notes.Add("OBS実行ファイルはありますが版数を読み取れませんでした: " & rel)
                    Return ""
                Catch ex As Exception
                    notes.Add("OBS版数の取得に失敗しました: " & ex.GetType().Name)
                    Return ""
                End Try
            End If
        Next
        notes.Add("OBS実行ファイル(obs64.exe)が見つからないためOBS本体の版数は未記録です")
        Return ""
    End Function

    Private Sub CollectInstallPlugins(installDir As String, env As EnvironmentManifest)
        For Each rel In {"obs-plugins\64bit", "obs-plugins\32bit"}
            Dim dir = Path.Combine(installDir, rel)
            If Not Directory.Exists(dir) Then Continue For
            Try
                For Each dllPath In Directory.GetFiles(dir, "*.dll")
                    If env.Plugins.Count >= MaxPlugins Then Return
                    Dim version = ""
                    Try
                        version = Global.System.Diagnostics.FileVersionInfo.GetVersionInfo(dllPath).FileVersion
                    Catch
                    End Try
                    env.Plugins.Add(New PluginVersionInfo With {
                        .Name = Path.GetFileNameWithoutExtension(dllPath),
                        .Version = If(version, "").Trim(),
                        .Source = "OBSインストール(" & rel & ")"})
                Next
            Catch ex As Exception
                env.Notes.Add("プラグインDLLの走査に失敗しました(" & rel & "): " & ex.GetType().Name)
            End Try
        Next
    End Sub

    Private Sub CollectConfigPlugins(targetDir As String, env As EnvironmentManifest)
        Dim pluginsDir = Path.Combine(targetDir, "plugins")
        If Not Directory.Exists(pluginsDir) Then Return
        Try
            For Each subDir In Directory.GetDirectories(pluginsDir)
                If env.Plugins.Count >= MaxPlugins Then Return
                env.Plugins.Add(New PluginVersionInfo With {
                    .Name = Path.GetFileName(subDir), .Version = "", .Source = "設定フォルダ(plugins)"})
            Next
        Catch ex As Exception
            env.Notes.Add("設定フォルダのplugins走査に失敗しました: " & ex.GetType().Name)
        End Try
    End Sub

    Private Sub CollectGameVersions(targetDir As String, env As EnvironmentManifest)
        ' Steamの appmanifest_*.acf(buildidを版数として記録)
        ' Directory.GetFiles(AllDirectories) はアクセス不可のフォルダが
        ' 1つあるだけで例外になり、読める .acf まで全滅する。そのため
        ' ディレクトリ単位で例外を処理する EnumerateTargetFiles 経由で
        ' 走査する(キャッシュ/ログ等の除外も同関数のルールが適用される)。
        Try
            Dim acfPaths = SnapshotStore.EnumerateTargetFiles(targetDir).
                Where(Function(p) Path.GetExtension(p).Equals(".acf", StringComparison.OrdinalIgnoreCase)).ToList()
            For Each acfPath In acfPaths
                If env.Games.Count >= MaxGames Then Exit For
                Try
                    Dim acfText = File.ReadAllText(acfPath, Text.Encoding.UTF8)
                    Dim buildId = ParseAcfValue(acfText, "buildid")
                    If String.IsNullOrEmpty(buildId) Then Continue For
                    Dim name = ParseAcfValue(acfText, "name")
                    env.Games.Add(New GameVersionInfo With {
                        .Name = If(String.IsNullOrEmpty(name), Path.GetFileNameWithoutExtension(acfPath), name),
                        .Version = buildId, .BuildId = buildId, .SourceFile = Path.GetFileName(acfPath)})
                Catch
                End Try
            Next
        Catch ex As Exception
            env.Notes.Add("ゲーム版数(.acf)の走査に失敗しました: " & ex.GetType().Name)
        End Try
        ' version.txt(先頭行を版数として記録)
        Dim versionTxt = Path.Combine(targetDir, "version.txt")
        If File.Exists(versionTxt) Then
            Try
                Dim line = File.ReadLines(versionTxt, Text.Encoding.UTF8).
                    FirstOrDefault(Function(l) Not String.IsNullOrWhiteSpace(l))
                If Not String.IsNullOrWhiteSpace(line) AndAlso env.Games.Count < MaxGames Then
                    Dim version = line.Trim()
                    If version.Length > 128 Then version = version.Substring(0, 128)
                    env.Games.Add(New GameVersionInfo With {
                        .Name = New DirectoryInfo(targetDir).Name, .Version = version,
                        .BuildId = "", .SourceFile = "version.txt"})
                End If
            Catch ex As Exception
                env.Notes.Add("version.txtの読み取りに失敗しました: " & ex.GetType().Name)
            End Try
        End If
        ' version.json({"version": "..."} 形式)
        Dim versionJson = Path.Combine(targetDir, "version.json")
        If File.Exists(versionJson) Then
            Try
                Using doc = JsonDocument.Parse(File.ReadAllText(versionJson, Text.Encoding.UTF8))
                    Dim element As JsonElement
                    If doc.RootElement.ValueKind = JsonValueKind.Object AndAlso
                       doc.RootElement.TryGetProperty("version", element) AndAlso
                       element.ValueKind = JsonValueKind.String AndAlso env.Games.Count < MaxGames Then
                        env.Games.Add(New GameVersionInfo With {
                            .Name = New DirectoryInfo(targetDir).Name, .Version = element.GetString(),
                            .BuildId = "", .SourceFile = "version.json"})
                    End If
                End Using
            Catch ex As Exception
                env.Notes.Add("version.jsonの読み取りに失敗しました: " & ex.GetType().Name)
            End Try
        End If
    End Sub

    ''' <summary>Steam .acf形式の "key" "value" から値を取り出す(テスト可能な純関数)。</summary>
    Public Function ParseAcfValue(text As String, key As String) As String
        If String.IsNullOrEmpty(text) OrElse String.IsNullOrEmpty(key) Then Return ""
        Dim tokens As New List(Of String)()
        Dim i = 0
        While i < text.Length
            If text(i) = """"c Then
                Dim endQuote = text.IndexOf(""""c, i + 1)
                If endQuote < 0 Then Exit While
                tokens.Add(text.Substring(i + 1, endQuote - i - 1))
                i = endQuote + 1
            Else
                i += 1
            End If
        End While
        For j = 0 To tokens.Count - 2
            If String.Equals(tokens(j), key, StringComparison.OrdinalIgnoreCase) Then Return tokens(j + 1)
        Next
        Return ""
    End Function

    ''' <summary>スナップショットフォルダへ environment.json を原子的に書き出す。</summary>
    Public Sub SaveTo(snapshotFolder As String, env As EnvironmentManifest)
        If env Is Nothing Then Return
        Try
            Dim json = JsonSerializer.Serialize(env, New JsonSerializerOptions With {.WriteIndented = True})
            Dim envPath = Path.Combine(snapshotFolder, "environment.json")
            Dim tempPath = envPath & ".tmp"
            File.WriteAllText(tempPath, json, New Text.UTF8Encoding(False))
            File.Move(tempPath, envPath, True)
        Catch
            ' 環境情報の書き出し失敗でスナップショット保存自体は失敗にしない
        End Try
    End Sub

    ''' <summary>画面表示用の短い要約(旧形式や未取得ならその旨)。</summary>
    Public Function Summarize(env As EnvironmentManifest) As String
        If env Is Nothing Then Return "環境情報: 記録なし(環境マニフェスト同梱前のスナップショットです)"
        Dim sb As New Text.StringBuilder()
        sb.AppendLine("環境情報 (" & env.CapturedAt & " 時点)")
        sb.AppendLine("OBS: " & If(String.IsNullOrEmpty(env.ObsVersion), "未記録", env.ObsVersion) &
                      If(String.IsNullOrEmpty(env.ObsInstallDir), "", " (" & env.ObsInstallDir & ")"))
        sb.AppendLine("プラグイン: " & env.Plugins.Count.ToString() & "件")
        For Each plugin In env.Plugins.Take(20)
            sb.AppendLine("  - " & plugin.Name & If(String.IsNullOrEmpty(plugin.Version), "", " " & plugin.Version) &
                          " [" & plugin.Source & "]")
        Next
        If env.Plugins.Count > 20 Then sb.AppendLine("  ... 他 " & (env.Plugins.Count - 20).ToString() & "件")
        sb.AppendLine("ゲーム版数: " & env.Games.Count.ToString() & "件")
        For Each game In env.Games.Take(20)
            sb.AppendLine("  - " & game.Name & " " & game.Version & " [" & game.SourceFile & "]")
        Next
        For Each note In env.Notes
            sb.AppendLine("注記: " & note)
        Next
        Return sb.ToString().TrimEnd()
    End Function
End Module

Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression

''' <summary>ダミーフォルダだけで保存・一覧・差分・マスクを検証する。実設定には触れない。</summary>
Public Module SelfTestRunner
    Private _passed As Integer
    Private _failed As Integer
    Private ReadOnly _lines As New List(Of String)()

    Private Sub Check(name As String, condition As Boolean)
        If condition Then
            _passed += 1 : _lines.Add("PASS: " & name)
        Else
            _failed += 1 : _lines.Add("FAIL: " & name)
        End If
    End Sub

    Public Function Run(outputDir As String) As Integer
        _passed = 0 : _failed = 0 : _lines.Clear()
        Directory.CreateDirectory(outputDir)
        Dim root = Path.Combine(Path.GetTempPath(), "HaishinSnapshotSelfTest-" & Guid.NewGuid().ToString("N"))
        Try
            Dim target = Path.Combine(root, "obs-studio-dummy")
            Dim store = Path.Combine(root, "store")
            Directory.CreateDirectory(Path.Combine(target, "basic", "profiles"))
            Directory.CreateDirectory(Path.Combine(target, "cache"))
            File.WriteAllText(Path.Combine(target, "global.ini"),
                              "[General]" & vbLf & "Language=ja-JP" & vbLf, New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(target, "basic", "profiles", "配信プロファイル.json"),
                              "{" & vbLf & "  ""name"": ""メイン配信""," & vbLf &
                              "  ""stream_key"": ""DUMMY-SECRET-VALUE-1""," & vbLf &
                              "  ""bitrate"": 6000" & vbLf & "}" & vbLf, New Text.UTF8Encoding(False))
            File.WriteAllBytes(Path.Combine(target, "scene.bin"), New Byte() {1, 2, 3, 4})
            File.WriteAllText(Path.Combine(target, "cache", "junk.txt"), "cache", New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(target, "debug.log"), "log", New Text.UTF8Encoding(False))

            Dim snap = SnapshotStore.CreateSnapshot(target, store, "配信前")
            Check("スナップショット作成", Directory.Exists(snap.FolderPath))
            Check("manifest生成", File.Exists(Path.Combine(snap.FolderPath, "manifest.json")))
            Check("対象ファイル3件(cache/log除外)", snap.Manifest.Files.Count = 3)
            Check("除外が記録される", snap.Manifest.Skipped.Count >= 2)
            Check("日本語パスを保存", File.Exists(SnapshotStore.SnapshotFilePath(snap, "basic\profiles\配信プロファイル.json")))
            Check("元ファイル不変更", File.ReadAllText(Path.Combine(target, "global.ini")).Contains("ja-JP"))
            Check("ラベル記録", snap.Manifest.Label = "配信前")
            Check("ハッシュ記録", snap.Manifest.Files.All(Function(f) f.Sha256.Length = 64))

            Dim listed = SnapshotStore.ListSnapshots(store)
            Check("一覧取得1件", listed.Count = 1 AndAlso listed(0).Manifest.Label = "配信前")

            ' 変更・追加・削除を作る(ダミーのみ)
            File.WriteAllText(Path.Combine(target, "basic", "profiles", "配信プロファイル.json"),
                              "{" & vbLf & "  ""name"": ""メイン配信""," & vbLf &
                              "  ""stream_key"": ""DUMMY-SECRET-VALUE-2""," & vbLf &
                              "  ""bitrate"": 8000" & vbLf & "}" & vbLf, New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(target, "new-game.ini"), "[Game]" & vbLf & "Fps=120" & vbLf, New Text.UTF8Encoding(False))
            File.Delete(Path.Combine(target, "scene.bin"))

            Dim diffs = DiffEngine.Compare(snap, target)
            Dim byPath = diffs.ToDictionary(Function(d) d.RelativePath, Function(d) d.Kind, StringComparer.OrdinalIgnoreCase)
            Check("変更検出", byPath("basic\profiles\配信プロファイル.json") = DiffKind.Changed)
            Check("同一検出", byPath("global.ini") = DiffKind.Same)
            Check("追加検出", byPath("new-game.ini") = DiffKind.AddedInCurrent)
            Check("削除検出", byPath("scene.bin") = DiffKind.OnlyInSnapshot)

            Dim textDiff = DiffEngine.TextDiff(
                SnapshotStore.SnapshotFilePath(snap, "basic\profiles\配信プロファイル.json"),
                Path.Combine(target, "basic", "profiles", "配信プロファイル.json"))
            Check("テキスト差分に変更行", textDiff.Contains("8000") AndAlso textDiff.Contains("6000"))
            Check("配信キーがマスクされる", Not textDiff.Contains("DUMMY-SECRET-VALUE"))
            Check("マスク表示あり", textDiff.Contains("********"))
            Check("MaskLine単体", Not Masking.MaskLine("password = hunter2dummy").Contains("hunter2dummy"))
            Check("通常行はそのまま", Masking.MaskLine("bitrate = 6000") = "bitrate = 6000")

            ' 2件目保存と一覧順序
            Dim snap2 = SnapshotStore.CreateSnapshot(target, store, "変更後")
            Check("2件目保存", snap2.Manifest.Files.Count = 3)
            Check("一覧2件", SnapshotStore.ListSnapshots(store).Count = 2)
            Dim diffs2 = DiffEngine.Compare(snap2, target)
            Check("保存直後は差分なし", diffs2.All(Function(d) d.Kind = DiffKind.Same))

            ' 基準マーク+メモ(作成時に付ける)
            Dim baseline = SnapshotStore.CreateSnapshot(target, store, "正常配信", True, "メイン配信 2026-12-20")
            Check("基準マーク付きで作成", baseline.Manifest.IsBaseline)
            Check("基準メモ付きで作成", baseline.Manifest.Memo = "メイン配信 2026-12-20")
            Dim reloaded = SnapshotStore.LoadSnapshot(baseline.FolderPath)
            Check("基準マークが再読み込みで残る", reloaded IsNot Nothing AndAlso reloaded.Manifest.IsBaseline)
            Check("基準メモが再読み込みで残る", reloaded.Manifest.Memo = "メイン配信 2026-12-20")
            Check("一覧表示に基準マークとメモ", reloaded.DisplayName.Contains("[基準]") AndAlso reloaded.DisplayName.Contains("メイン配信 2026-12-20"))

            ' 既存スナップショットへ付け直し/解除
            SnapshotStore.SetBaselineAndMemo(snap, True, "後付け基準 2026-12-19")
            Dim snapReloaded = SnapshotStore.LoadSnapshot(snap.FolderPath)
            Check("既存へ基準マーク後付け", snapReloaded.Manifest.IsBaseline AndAlso snapReloaded.Manifest.Memo = "後付け基準 2026-12-19")
            SnapshotStore.SetBaselineAndMemo(snap, False, "")
            Dim snapCleared = SnapshotStore.LoadSnapshot(snap.FolderPath)
            Check("基準マーク解除とメモ消去", Not snapCleared.Manifest.IsBaseline AndAlso snapCleared.Manifest.Memo = "")
            Check("通常表示に基準マークなし", Not snapCleared.DisplayName.Contains("[基準]"))

            ' 旧形式manifest(基準項目なし)も読める
            Dim legacyDir = Path.Combine(store, "legacy-snapshot")
            Directory.CreateDirectory(Path.Combine(legacyDir, "files"))
            File.WriteAllText(Path.Combine(legacyDir, "manifest.json"),
                              "{""Label"":""旧形式"",""CreatedAt"":""2026-12-01 00:00:00"",""TargetName"":""obs"",""Files"":[],""Skipped"":[]}",
                              New Text.UTF8Encoding(False))
            Dim legacy = SnapshotStore.LoadSnapshot(legacyDir)
            Check("旧形式manifest互換", legacy IsNot Nothing AndAlso Not legacy.Manifest.IsBaseline AndAlso legacy.Manifest.Memo = "")
            Check("旧形式manifestではタイトル空・タグ空", legacy IsNot Nothing AndAlso legacy.Manifest.StreamTitle = "" AndAlso legacy.Manifest.Tags.Count = 0)

            ' 配信タイトル・タグ・メモの付け直しと検索/絞り込み (hub task 311)
            SnapshotStore.SetSnapshotMeta(baseline, "第10回 雑談配信", "雑談, ゲーム, 雑談", "検索用メモ")
            Dim metaReloaded = SnapshotStore.LoadSnapshot(baseline.FolderPath)
            Check("配信タイトルが再読み込みで残る", metaReloaded.Manifest.StreamTitle = "第10回 雑談配信")
            Check("タグの重複が除かれる", metaReloaded.Manifest.Tags.Count = 2 AndAlso metaReloaded.Manifest.Tags(0) = "雑談")
            Check("メタ経由でメモも更新される", metaReloaded.Manifest.Memo = "検索用メモ")
            Check("一覧表示に配信タイトルとタグ", metaReloaded.DisplayName.Contains("第10回 雑談配信") AndAlso metaReloaded.DisplayName.Contains("雑談"))
            Dim allSnaps = SnapshotStore.ListSnapshots(store)
            Check("キーワード検索で配信タイトルに一致", SnapshotStore.FilterSnapshots(allSnaps, "雑談配信", "").Any(Function(s) s.FolderPath = baseline.FolderPath))
            Check("キーワード検索でメモに一致", SnapshotStore.FilterSnapshots(allSnaps, "検索用", "").Any(Function(s) s.FolderPath = baseline.FolderPath))
            Check("タグ絞り込みで一致", SnapshotStore.FilterSnapshots(allSnaps, "", "ゲーム").Any(Function(s) s.FolderPath = baseline.FolderPath))
            Check("タグ絞り込みで不一致は除外", SnapshotStore.FilterSnapshots(allSnaps, "", "存在しないタグ").Count = 0)
            Check("キーワード不一致は除外", SnapshotStore.FilterSnapshots(allSnaps, "絶対に無い語XYZ", "").Count = 0)
            Check("絞り込みなしは全件", SnapshotStore.FilterSnapshots(allSnaps, "", "").Count = allSnaps.Count)
            Check("タグ収集にゲームが含まれる", SnapshotStore.CollectTags(allSnaps).Contains("ゲーム"))
            Check("タグ解析は読点と空白も区切る", SnapshotStore.ParseTags("a、b c").Count = 3)

            ' 環境情報マニフェスト (hub task 306)
            Dim envSnap = SnapshotStore.CreateSnapshot(target, store, "環境付き", False, "", "31.0.2", "メインシーン", "", "plugin-a, plugin-b")
            Check("環境情報がmanifestに記録される", envSnap.Manifest.Environment.ObsVersion = "31.0.2" AndAlso envSnap.Manifest.Environment.SceneCollection = "メインシーン")
            Check("プラグインが記録される", envSnap.Manifest.Environment.Plugins.Count = 2)
            Check("environment.txtが同梱される", File.Exists(Path.Combine(envSnap.FolderPath, "environment.txt")))
            Dim envText = File.ReadAllText(Path.Combine(envSnap.FolderPath, "environment.txt"))
            Check("environment.txtにOBSバージョンとシーン名", envText.Contains("OBSバージョン: 31.0.2") AndAlso envText.Contains("メインシーン"))
            Dim envReloaded = SnapshotStore.LoadSnapshot(envSnap.FolderPath)
            Check("環境情報が再読み込みで残る", envReloaded IsNot Nothing AndAlso envReloaded.Manifest.Environment.ObsVersion = "31.0.2")
            Check("一覧表示にOBSバージョン", envReloaded.DisplayName.Contains("OBS: 31.0.2"))
            Check("環境なしスナップショットにはenvironment.txtを作らない", Not File.Exists(Path.Combine(snap.FolderPath, "environment.txt")))
            SnapshotStore.SetEnvironment(snap, "30.1.0", "", "", "")
            Dim envAttached = SnapshotStore.LoadSnapshot(snap.FolderPath)
            Check("既存へ環境情報を後付けできる", envAttached.Manifest.Environment.ObsVersion = "30.1.0" AndAlso File.Exists(Path.Combine(snap.FolderPath, "environment.txt")))
            Check("旧形式manifestでは環境情報が空", legacy IsNot Nothing AndAlso legacy.Manifest.Environment IsNot Nothing AndAlso Not legacy.Manifest.Environment.HasAny)
            Check("存在しない実行ファイルのバージョンは空", SnapshotStore.GetFileVersion(Path.Combine(root, "no-such.exe")) = "")

            Check("manifest保存後に一時ファイルが残らない",
                  Not File.Exists(Path.Combine(baseline.FolderPath, "manifest.json.tmp")))
            Dim brokenDir = Path.Combine(store, "broken-snapshot")
            Directory.CreateDirectory(brokenDir)
            File.WriteAllText(Path.Combine(brokenDir, "manifest.json"), "{broken", New Text.UTF8Encoding(False))
            Check("壊れたmanifestがあっても一覧が読める", SnapshotStore.ListSnapshots(store).Count >= 3)

            ' ---- ZIP書き出し/取り込みプレビュー ----
            Dim zipPath = Path.Combine(root, "export.zip")
            Dim exported = SnapshotArchive.ExportSnapshot(baseline, zipPath)
            Check("ZIP書き出し", File.Exists(zipPath))
            Check("ZIPマニフェストに保存日時とファイル一覧", exported.CreatedAt = baseline.Manifest.CreatedAt AndAlso exported.Files.Count = baseline.Manifest.Files.Count)
            Check("ZIPマニフェストに全ファイルのSHA-256", exported.Files.All(Function(f) f.Sha256.Length = 64))
            Using zip = ZipFile.OpenRead(zipPath)
                Check("ZIP内にarchive-manifest.json", zip.GetEntry("archive-manifest.json") IsNot Nothing)
                Check("ZIP内に実ファイル", zip.GetEntry("files/global.ini") IsNot Nothing AndAlso zip.GetEntry("files/basic/profiles/配信プロファイル.json") IsNot Nothing)
            End Using
            Dim readBack = SnapshotArchive.ReadArchiveManifest(zipPath)
            Check("ZIPマニフェスト読み戻し", readBack.Label = baseline.Manifest.Label AndAlso readBack.Files.Count = exported.Files.Count)

            ' プレビュー: 空の取り込み先では全件新規、かつプレビューは一切書き込まない
            Dim importTarget = Path.Combine(root, "import-target")
            Directory.CreateDirectory(importTarget)
            Dim previewNew = SnapshotArchive.BuildImportPreview(zipPath, importTarget)
            Check("プレビュー全件新規", previewNew.NewCount = exported.Files.Count AndAlso previewNew.ConflictCount = 0 AndAlso previewNew.CorruptCount = 0)
            Check("プレビューは書き込まない", Directory.GetFiles(importTarget, "*", SearchOption.AllDirectories).Length = 0)

            ' 競合を作ってプレビュー: 競合として出て、プレビュー後も対象は変わらない
            File.WriteAllText(Path.Combine(importTarget, "global.ini"), "CONFLICT-CONTENT", New Text.UTF8Encoding(False))
            Dim previewConflict = SnapshotArchive.BuildImportPreview(zipPath, importTarget)
            Check("プレビューで競合検出", previewConflict.ConflictCount = 1 AndAlso
                  previewConflict.Items.Single(Function(i) i.RelativePath = "global.ini").Status = SnapshotArchive.ImportItemStatus.Conflict)
            Check("プレビュー後も競合ファイル不変更", File.ReadAllText(Path.Combine(importTarget, "global.ini")) = "CONFLICT-CONTENT")

            ' 上書きなし取り込み: 競合は飛ばし、他は書き込む(黙って上書きしない)
            Dim appliedNoOverwrite = SnapshotArchive.ApplyImport(previewConflict, False)
            Check("上書きなし取り込みで競合を省略", appliedNoOverwrite.SkippedConflicts = 1 AndAlso appliedNoOverwrite.Written = exported.Files.Count - 1)
            Check("競合ファイルは上書きされていない", File.ReadAllText(Path.Combine(importTarget, "global.ini")) = "CONFLICT-CONTENT")
            Check("新規ファイルは取り込まれた", SnapshotStore.ComputeSha256(Path.Combine(importTarget, "new-game.ini")) =
                  exported.Files.Single(Function(f) f.RelativePath = "new-game.ini").Sha256)

            ' 上書きあり取り込み(明示指定): 競合がZIPの内容になる
            Dim previewAgain = SnapshotArchive.BuildImportPreview(zipPath, importTarget)
            Check("再プレビューで同一+競合", previewAgain.SameCount = exported.Files.Count - 1 AndAlso previewAgain.ConflictCount = 1)
            Dim appliedOverwrite = SnapshotArchive.ApplyImport(previewAgain, True)
            Check("上書きあり取り込みで競合を書き込み", appliedOverwrite.Written = 1)
            Check("上書き後はハッシュ一致", SnapshotStore.ComputeSha256(Path.Combine(importTarget, "global.ini")) =
                  exported.Files.Single(Function(f) f.RelativePath = "global.ini").Sha256)

            ' 破損ZIP: 実データを書き換えるとプレビューで破損になり、取り込みは中止される
            Dim corruptZip = Path.Combine(root, "corrupt.zip")
            File.Copy(zipPath, corruptZip)
            Using zip = ZipFile.Open(corruptZip, ZipArchiveMode.Update)
                Dim entry = zip.GetEntry("files/global.ini")
                entry.Delete()
                Dim replaced = zip.CreateEntry("files/global.ini")
                Using s = replaced.Open()
                    Dim bytes = New Text.UTF8Encoding(False).GetBytes("tampered")
                    s.Write(bytes, 0, bytes.Length)
                End Using
            End Using
            Dim previewCorrupt = SnapshotArchive.BuildImportPreview(corruptZip, importTarget)
            Check("破損ZIPをプレビューで検出", previewCorrupt.CorruptCount >= 1)
            Dim corruptThrew = False
            Try
                SnapshotArchive.ApplyImport(previewCorrupt, True)
            Catch ex As InvalidDataException
                corruptThrew = True
            End Try
            Check("破損ZIPの取り込みは中止", corruptThrew)

            ' 存在しない対象は例外
            Dim threw = False
            Try
                SnapshotStore.CreateSnapshot(Path.Combine(root, "missing"), store, "x")
            Catch ex As DirectoryNotFoundException
                threw = True
            End Try
            Check("対象なしで例外", threw)
            Check("ラベル整形", SnapshotStore.SanitizeLabel("a/b c") = "a_b_c")
            Check("テキスト判定", SnapshotStore.IsTextFile("a.json") AndAlso Not SnapshotStore.IsTextFile("a.bin"))
        Catch ex As Exception
            _failed += 1
            _lines.Add("FAIL: 例外 " & ex.ToString())
        Finally
            Try
                If Directory.Exists(root) Then Directory.Delete(root, True)
            Catch
            End Try
        End Try

        _lines.Insert(0, "配信・ゲーム設定スナップショット工房 (" & Edition.EditionName & ") selftest: " &
                       _passed.ToString() & "/" & (_passed + _failed).ToString() & " 合格")
        File.WriteAllLines(Path.Combine(outputDir, "selftest-report.txt"), _lines, New Text.UTF8Encoding(False))
        For Each line In _lines
            Console.WriteLine(line)
        Next
        Return If(_failed = 0, 0, 1)
    End Function
End Module

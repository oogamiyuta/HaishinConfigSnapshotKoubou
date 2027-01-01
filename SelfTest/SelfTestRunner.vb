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

            ' hub344: 健全性チェック (読み取り専用)。専用の保存先で検証し、他の検証へ影響させない
            Dim healthStore = Path.Combine(root, "store-health")
            Dim healthSnap = SnapshotStore.CreateSnapshot(target, healthStore, "健全性チェック用")
            Dim health = SnapshotHealthCheck.Verify(healthSnap)
            Check("健全性チェック: 全ファイル正常", health.AllHealthy AndAlso health.FileCount = healthSnap.Manifest.Files.Count)
            Check("健全性チェック: エラーファイルなし", health.ErrorFiles.Count = 0)
            Dim healthSummary = SnapshotHealthCheck.FormatSummary(healthSnap, health)
            Check("健全性チェック: 要約にファイル数", healthSummary.Contains("ファイル数: " & healthSnap.Manifest.Files.Count.ToString()))
            ' スナップショット側の1ファイルを壊し、1ファイルを消す (対象フォルダは触らない)
            File.WriteAllBytes(SnapshotStore.SnapshotFilePath(healthSnap, "scene.bin"), New Byte() {9, 9, 9})
            File.Delete(SnapshotStore.SnapshotFilePath(healthSnap, "global.ini"))
            Dim health2 = SnapshotHealthCheck.Verify(healthSnap)
            Check("健全性チェック: 破損と欠落を検出", health2.ErrorFiles.Count = 2)
            Check("健全性チェック: エラーファイル名に破損ファイル", health2.ErrorFiles.Contains("scene.bin"))
            Check("健全性チェック: エラーファイル名に欠落ファイル", health2.ErrorFiles.Contains("global.ini"))
            Check("健全性チェック: 対象フォルダは不変更",
                  File.Exists(Path.Combine(target, "global.ini")) AndAlso
                  File.ReadAllBytes(Path.Combine(target, "scene.bin")).Length = 4)

            Dim listed = SnapshotStore.ListSnapshots(store)
            Check("一覧取得1件", listed.Count = 1 AndAlso listed(0).Manifest.Label = "配信前")

            ' 変更・追加・削除を作る(ダミーのみ)
            File.WriteAllText(Path.Combine(target, "basic", "profiles", "配信プロファイル.json"),
                              "{" & vbLf & "  ""name"": ""メイン配信""," & vbLf &
                              "  ""stream_key"": ""DUMMY-SECRET-VALUE-2""," & vbLf &
                              "  ""bitrate"": 8000" & vbLf & "}" & vbLf, New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(target, "new-game.ini"), "[Game]" & vbLf & "Fps=120" & vbLf, New Text.UTF8Encoding(False))
            File.Delete(Path.Combine(target, "scene.bin"))

            ' hub360: 復元前の現在の状態を専用保存先に退避する
            Dim preStore = Path.Combine(root, "store-prerestore")
            Dim preTarget = Path.Combine(root, "prerestore-dummy")
            Directory.CreateDirectory(preTarget)
            Dim preFile = Path.Combine(preTarget, "settings.ini")
            File.WriteAllText(preFile, "Value=before", New Text.UTF8Encoding(False))
            Dim restoreTarget = SnapshotStore.CreateSnapshot(preTarget, preStore, "復元対象A")
            Dim originalHash = SnapshotStore.ComputeSha256(SnapshotStore.SnapshotFilePath(restoreTarget, "settings.ini"))
            File.WriteAllText(preFile, "Value=current", New Text.UTF8Encoding(False))
            Dim preSnap = RestorePreSave.CreatePreRestoreSnapshot(preTarget, preStore, restoreTarget)
            Dim preHash = SnapshotStore.ComputeSha256(SnapshotStore.SnapshotFilePath(preSnap, "settings.ini"))
            Check("復元前保存: ラベルに復元対象と日時", preSnap.Manifest.Label.StartsWith("復元前自動保存") AndAlso
                  preSnap.Manifest.Label.Contains(restoreTarget.Manifest.Label) AndAlso preSnap.Manifest.Label.Contains(restoreTarget.Manifest.CreatedAt))
            Check("復元前保存: 現在の内容を保存", preHash = SnapshotStore.ComputeSha256(preFile) AndAlso preHash <> originalHash)
            Dim preList = SnapshotStore.ListSnapshots(preStore)
            Check("復元前保存: 一覧で2件を区別", preList.Count = 2 AndAlso
                  preList.Any(Function(s) s.FolderPath = restoreTarget.FolderPath AndAlso s.Manifest.Label = restoreTarget.Manifest.Label) AndAlso
                  preList.Any(Function(s) s.FolderPath = preSnap.FolderPath AndAlso s.Manifest.Label = preSnap.Manifest.Label) AndAlso
                  preSnap.DisplayName <> restoreTarget.DisplayName)
            Check("復元前保存: 復元対象は不変更", SnapshotStore.ComputeSha256(SnapshotStore.SnapshotFilePath(restoreTarget, "settings.ini")) = originalHash)
            Check("復元前保存: 対象と日時をメモに記録", preSnap.Manifest.Memo.Contains(restoreTarget.Manifest.Label) AndAlso
                  preSnap.Manifest.Memo.Contains(restoreTarget.Manifest.CreatedAt))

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

            ' ---- HTML差分レポート書き出し (hub322 / hub484) ----
            Dim reportHtml = DiffHtmlReport.BuildHtml(snap, diffs)
            Check("HTMLレポート生成", reportHtml.Contains("<table") AndAlso reportHtml.Contains("差分レポート"))
            Check("HTMLレポートに変更ファイル", reportHtml.Contains("配信プロファイル.json"))
            Check("HTMLレポートに変更種別", reportHtml.Contains("変更") AndAlso reportHtml.Contains("追加(現在のみ)"))
            Check("HTMLレポートは外部リソースなし",
                  Not reportHtml.Contains("http://") AndAlso Not reportHtml.Contains("https://") AndAlso
                  Not reportHtml.Contains("<script") AndAlso Not reportHtml.Contains("<link"))
            Check("HTMLレポートに秘密情報を含まない", Not reportHtml.Contains("DUMMY-SECRET-VALUE"))
            ' 表の行生成: ファイル名・変更項目・変更前後の値(サイズ)が1行になる
            Dim knownDiffs = New List(Of DiffEntry) From {
                New DiffEntry With {.RelativePath = "basic\profiles\known.json", .Kind = DiffKind.Changed,
                                    .SnapshotSize = 1234, .CurrentSize = 5678},
                New DiffEntry With {.RelativePath = "only-current.ini", .Kind = DiffKind.AddedInCurrent,
                                    .SnapshotSize = -1, .CurrentSize = 42}}
            Dim knownHtml = DiffHtmlReport.BuildHtml(snap, knownDiffs)
            Check("HTML表ヘッダー行生成", knownHtml.Contains("<tr><th>ファイル名</th><th>変更項目</th><th>変更前(保存時サイズ)</th><th>変更後(現在サイズ)</th></tr>"))
            Check("HTML表の行生成(変更)", knownHtml.Contains("<tr class=""changed""><td>basic\profiles\known.json</td><td>変更</td>") AndAlso
                  knownHtml.Contains((1234).ToString("#,##0")) AndAlso knownHtml.Contains((5678).ToString("#,##0")))
            Check("HTML表の行生成(追加・変更前なし)", knownHtml.Contains("<tr class=""added""><td>only-current.ini</td><td>追加(現在のみ)</td>") AndAlso
                  knownHtml.Contains("<td class=""num"">-</td>"))
            Dim evilDiffs = New List(Of DiffEntry) From {
                New DiffEntry With {.RelativePath = "<b>&.ini", .Kind = DiffKind.Changed,
                                    .SnapshotSize = 1, .CurrentSize = 2}}
            Dim evilHtml = DiffHtmlReport.BuildHtml(snap, evilDiffs)
            Check("HTMLエスケープ", evilHtml.Contains("&lt;b&gt;&amp;.ini") AndAlso Not evilHtml.Contains("<b>&.ini"))
            ' 空差分: ヘッダーと「差分はありません」だけが出て、データ行は出ない
            Dim emptySnap = New SnapshotInfo With {
                .Manifest = New SnapshotManifest With {.Label = "空テスト", .CreatedAt = "2026-12-22 00:00:00", .TargetName = "obs"}}
            Dim emptyHtml = DiffHtmlReport.BuildHtml(emptySnap, New List(Of DiffEntry)())
            Check("HTML空差分", emptyHtml.Contains("<th>ファイル名</th>") AndAlso emptyHtml.Contains("差分はありません") AndAlso
                  emptyHtml.Contains("変更 0件") AndAlso Not emptyHtml.Contains("class=""changed"""))
            Check("HTML空差分(Nothingでも生成)", DiffHtmlReport.BuildHtml(emptySnap, Nothing).Contains("差分はありません"))
            Dim reportPath = Path.Combine(root, "diff-report.html")
            Check("HTMLレポート書き出し", DiffHtmlReport.ExportHtml(snap, diffs, reportPath) AndAlso File.Exists(reportPath))
            Check("HTMLレポート書き出し失敗時はFalse",
                  Not DiffHtmlReport.ExportHtml(snap, diffs, Path.Combine(root, "no-such-dir", "x", "report.html")))
            Check("MaskLine単体", Not Masking.MaskLine("password = hunter2dummy").Contains("hunter2dummy"))
            Check("通常行はそのまま", Masking.MaskLine("bitrate = 6000") = "bitrate = 6000")

            ' hub371: OBSのservice.jsonなどのkey名も表示時に伏せる
            Dim dummySecret = "DUMMY-SECRET-VALUE-9"
            Check("マスク: JSONのkey", Not Masking.MaskLine("""key"": """ & dummySecret & """").Contains(dummySecret))
            Check("マスク: StreamKey", Not Masking.MaskLine("StreamKey=" & dummySecret).Contains(dummySecret))
            Check("マスク: api_key", Not Masking.MaskLine("api_key: " & dummySecret).Contains(dummySecret))
            Check("マスク: 通常のJSONとINIは不変更", Masking.MaskLine("""name"": ""メイン配信""") = """name"": ""メイン配信""" AndAlso
                  Masking.MaskLine("Language=ja-JP") = "Language=ja-JP")
            Dim secretBefore = Path.Combine(root, "service-before.json")
            Dim secretAfter = Path.Combine(root, "service-after.json")
            File.WriteAllText(secretBefore, """key"": ""DUMMY-SECRET-BEFORE""", New Text.UTF8Encoding(False))
            File.WriteAllText(secretAfter, """key"": ""DUMMY-SECRET-AFTER""", New Text.UTF8Encoding(False))
            Dim secretDiff = DiffEngine.TextDiff(secretBefore, secretAfter)
            Check("マスク: keyだけが異なる差分に秘密値を出さない", Not secretDiff.Contains("DUMMY-SECRET-BEFORE") AndAlso
                  Not secretDiff.Contains("DUMMY-SECRET-AFTER") AndAlso secretDiff.Contains("********"))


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

            ' ---- 基準は1件だけ+基準との比較 (hub380) ----
            Dim noBaselineStore = Path.Combine(root, "store-nobaseline")
            Directory.CreateDirectory(noBaselineStore)
            Check("基準なしではFindBaselineがNothing", SnapshotStore.FindBaseline(noBaselineStore) Is Nothing)
            Check("基準なしの案内文(日本語)", SnapshotStore.NoBaselineMessage.Contains("基準スナップショットが設定されていません"))
            SnapshotStore.SetBaselineAndMemo(snap, True, "第一の基準")
            Check("基準を設定できる", SnapshotStore.FindBaseline(store) IsNot Nothing AndAlso
                  SnapshotStore.FindBaseline(store).FolderPath = snap.FolderPath)
            SnapshotStore.SetBaselineAndMemo(snap2, True, "第二の基準")
            Dim snapAfterSecond = SnapshotStore.LoadSnapshot(snap.FolderPath)
            Dim baselineAfterSecond = SnapshotStore.LoadSnapshot(baseline.FolderPath)
            Check("基準は1件だけ(前の基準は外れる)", Not snapAfterSecond.Manifest.IsBaseline AndAlso Not baselineAfterSecond.Manifest.IsBaseline)
            Check("基準は1件だけ(件数)", SnapshotStore.ListSnapshots(store).Where(Function(s) s.Manifest.IsBaseline).Count() = 1)
            Check("基準は1件だけ(FindBaselineは最新)", SnapshotStore.FindBaseline(store).FolderPath = snap2.FolderPath)
            Dim createdBaseline = SnapshotStore.CreateSnapshot(target, store, "作成時の基準", True, "作成時に基準指定")
            Check("作成時に基準指定すると他は外れる", Not SnapshotStore.LoadSnapshot(snap2.FolderPath).Manifest.IsBaseline AndAlso
                  SnapshotStore.FindBaseline(store).FolderPath = createdBaseline.FolderPath)
            File.WriteAllText(Path.Combine(target, "global.ini"),
                              "[General]" & vbLf & "Language=en-US" & vbLf, New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(target, "extra.ini"), "[Extra]" & vbLf & "A=1" & vbLf, New Text.UTF8Encoding(False))
            File.Delete(Path.Combine(target, "new-game.ini"))
            Dim baselineFound = SnapshotStore.FindBaseline(store)
            Dim baselineDiffs = DiffEngine.Compare(baselineFound, target)
            Dim baselineByPath = baselineDiffs.ToDictionary(Function(d) d.RelativePath, Function(d) d.Kind, StringComparer.OrdinalIgnoreCase)
            Check("基準との比較で変更検出", baselineByPath("global.ini") = DiffKind.Changed)
            Check("基準との比較で追加検出", baselineByPath("extra.ini") = DiffKind.AddedInCurrent)
            Check("基準との比較で削除検出", baselineByPath("new-game.ini") = DiffKind.OnlyInSnapshot)
            Check("基準との比較で差分あり", baselineDiffs.Any(Function(d) d.Kind <> DiffKind.Same))

            ' 旧形式manifest(基準項目なし)も読める
            Dim legacyDir = Path.Combine(store, "legacy-snapshot")
            Directory.CreateDirectory(Path.Combine(legacyDir, "files"))
            File.WriteAllText(Path.Combine(legacyDir, "manifest.json"),
                              "{""Label"":""旧形式"",""CreatedAt"":""2026-12-01 00:00:00"",""TargetName"":""obs"",""Files"":[],""Skipped"":[]}",
                              New Text.UTF8Encoding(False))
            Dim legacy = SnapshotStore.LoadSnapshot(legacyDir)
            Check("旧形式manifest互換", legacy IsNot Nothing AndAlso Not legacy.Manifest.IsBaseline AndAlso legacy.Manifest.Memo = "")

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


            ' ---- 環境マニフェスト同梱(#469) ----
            ' ダミーOBSインストール先(実OBSには触れない。版数は空ファイルなので未記録扱い)
            Dim installDir = Path.Combine(root, "obs-install-dummy")
            Directory.CreateDirectory(Path.Combine(installDir, "bin", "64bit"))
            Directory.CreateDirectory(Path.Combine(installDir, "obs-plugins", "64bit"))
            File.WriteAllBytes(Path.Combine(installDir, "bin", "64bit", "obs64.exe"), New Byte() {1})
            File.WriteAllBytes(Path.Combine(installDir, "obs-plugins", "64bit", "cool-plugin.dll"), New Byte() {2})
            ' ダミーゲームフォルダ(Steam .acf と version.txt)
            Dim gameTarget = Path.Combine(root, "game-dummy")
            Directory.CreateDirectory(gameTarget)
            File.WriteAllText(Path.Combine(gameTarget, "appmanifest_480.acf"),
                              """AppState""" & vbLf & "{" & vbLf &
                              "  ""appid""  ""480""" & vbLf &
                              "  ""name""  ""Dummy Game""" & vbLf &
                              "  ""buildid""  ""12345678""" & vbLf & "}" & vbLf,
                              New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(gameTarget, "version.txt"), "1.20.1" & vbLf, New Text.UTF8Encoding(False))

            Check("acf解析(buildid)", EnvironmentCollector.ParseAcfValue("""name"" ""X"" ""buildid"" ""999""", "buildid") = "999")
            Check("acf解析(無いキーは空)", EnvironmentCollector.ParseAcfValue("""name"" ""X""", "buildid") = "")

            Dim envSnap = SnapshotStore.CreateSnapshot(gameTarget, store, "環境付き", False, "", installDir)
            Check("環境マニフェストが記録される", envSnap.Manifest.Environment IsNot Nothing)
            Check("環境にOBSインストール先が残る", envSnap.Manifest.Environment.ObsInstallDir = installDir)
            Check("プラグインDLLが環境に含まれる",
                  envSnap.Manifest.Environment.Plugins.Any(Function(pl) pl.Name = "cool-plugin"))
            Check("ゲーム版数(acf buildid)が環境に含まれる",
                  envSnap.Manifest.Environment.Games.Any(Function(g) g.Name = "Dummy Game" AndAlso g.BuildId = "12345678"))
            Check("ゲーム版数(version.txt)が環境に含まれる",
                  envSnap.Manifest.Environment.Games.Any(Function(g) g.SourceFile = "version.txt" AndAlso g.Version = "1.20.1"))
            Check("environment.jsonが同梱される", File.Exists(Path.Combine(envSnap.FolderPath, "environment.json")))
            Dim envReloaded = SnapshotStore.LoadSnapshot(envSnap.FolderPath)
            Check("環境マニフェストが再読み込みで残る",
                  envReloaded IsNot Nothing AndAlso envReloaded.Manifest.Environment IsNot Nothing AndAlso
                  envReloaded.Manifest.Environment.Games.Count = envSnap.Manifest.Environment.Games.Count)

            ' 設定フォルダ側plugins(OBS設定ダミーへ空フォルダを追加。ファイル数には影響しない)
            Directory.CreateDirectory(Path.Combine(target, "plugins", "my-config-plugin"))
            Dim envSnap2 = SnapshotStore.CreateSnapshot(target, store, "OBS環境", False, "", installDir)
            Check("設定フォルダのプラグインが環境に含まれる",
                  envSnap2.Manifest.Environment.Plugins.Any(Function(pl) pl.Name = "my-config-plugin"))

            ' 存在しないインストール先でも例外にせず注記が残る
            Dim envMissing = EnvironmentCollector.Collect(gameTarget, Path.Combine(root, "no-such-install"))
            Check("OBS先が無くても環境収集は続行", envMissing IsNot Nothing AndAlso envMissing.Notes.Count >= 1 AndAlso envMissing.Games.Count >= 1)
            Check("旧形式manifestの環境はNothing", legacy.Manifest.Environment Is Nothing)
            Check("環境要約にOBSとプラグイン件数", EnvironmentCollector.Summarize(envSnap.Manifest.Environment).Contains("プラグイン"))
            Check("環境要約(旧形式)", EnvironmentCollector.Summarize(Nothing).Contains("記録なし"))

            ' 環境付きZIP: マニフェストと environment.json に環境情報が同梱される
            Dim envZipPath = Path.Combine(root, "export-env.zip")
            Dim envExported = SnapshotArchive.ExportSnapshot(envSnap, envZipPath)
            Check("ZIPマニフェストに環境情報", envExported.Environment IsNot Nothing AndAlso
                  envExported.Environment.Games.Any(Function(g) g.BuildId = "12345678"))
            Using zip = ZipFile.OpenRead(envZipPath)
                Check("ZIP内にenvironment.json", zip.GetEntry("environment.json") IsNot Nothing)
            End Using
            Dim envReadBack = SnapshotArchive.ReadArchiveManifest(envZipPath)
            Check("ZIP読み戻しで環境情報が残る", envReadBack.Environment IsNot Nothing AndAlso
                  envReadBack.Environment.Plugins.Any(Function(pl) pl.Name = "cool-plugin"))

            ' ---- ゲーム版数走査の堅牢化(Codex指摘) ----
            ' 読める .acf / 除外(cache・logs)配下の .acf / アクセス不可フォルダを混在させる。
            Dim resilientTarget = Path.Combine(root, "game-resilient")
            Directory.CreateDirectory(Path.Combine(resilientTarget, "steamapps"))
            Directory.CreateDirectory(Path.Combine(resilientTarget, "cache"))
            Directory.CreateDirectory(Path.Combine(resilientTarget, "logs"))
            Dim acfTemplate As Func(Of String, String, String) =
                Function(appName, buildId)
                    Return """AppState""" & vbLf & "{" & vbLf &
                           "  ""name""  """ & appName & """" & vbLf &
                           "  ""buildid""  """ & buildId & """" & vbLf & "}" & vbLf
                End Function
            File.WriteAllText(Path.Combine(resilientTarget, "steamapps", "appmanifest_111.acf"),
                              acfTemplate("Readable Game", "11111111"), New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(resilientTarget, "cache", "appmanifest_222.acf"),
                              acfTemplate("Cached Game", "22222222"), New Text.UTF8Encoding(False))
            File.WriteAllText(Path.Combine(resilientTarget, "logs", "appmanifest_333.acf"),
                              acfTemplate("Logged Game", "33333333"), New Text.UTF8Encoding(False))

            ' 読めないフォルダ: 実在しない先へのジャンクションを作る。
            ' このフォルダの列挙は例外になるため、フォルダ単位で処理しない
            ' 走査では全体が止まる。ACL拒否は管理者実行では効かない環境が
            ' あるため、確実に失敗するこちらで再現する。
            Dim brokenLink = Path.Combine(resilientTarget, "broken-link")
            Dim brokenEffective = False
            Try
                Dim mklinkInfo As New Global.System.Diagnostics.ProcessStartInfo(
                    "cmd.exe",
                    "/c mklink /J " & brokenLink & " " & Path.Combine(root, "missing-target-xyz")) With {
                    .UseShellExecute = False, .CreateNoWindow = True}
                Using proc = Global.System.Diagnostics.Process.Start(mklinkInfo)
                    proc.WaitForExit(10000)
                    brokenEffective = (proc.ExitCode = 0)
                End Using
                If brokenEffective Then
                    Try
                        Directory.GetFiles(brokenLink)
                        brokenEffective = False
                    Catch
                        brokenEffective = True
                    End Try
                End If
            Catch
                brokenEffective = False
            End Try
            Try
                Dim resilientEnv = EnvironmentCollector.Collect(resilientTarget, Path.Combine(root, "no-such-install"))
                Check("ゲーム版数: 読めるacfは収集される", resilientEnv.Games.Any(Function(g) g.BuildId = "11111111"))
                Check("ゲーム版数: cache配下のacfは除外される", Not resilientEnv.Games.Any(Function(g) g.BuildId = "22222222"))
                Check("ゲーム版数: logs配下のacfは除外される", Not resilientEnv.Games.Any(Function(g) g.BuildId = "33333333"))
                If brokenEffective Then
                    Check("ゲーム版数: 読めないフォルダがあっても全滅しない",
                          resilientEnv.Games.Any(Function(g) g.BuildId = "11111111"))
                End If
            Finally
                ' 後始末(全体削除)ができるようリンクを先に外す
                Try
                    If Directory.Exists(brokenLink) Then Directory.Delete(brokenLink, False)
                Catch
                End Try
            End Try

            ' ---- OBS主要項目の変更要約 (hub353、読み取り専用) ----
            Dim iniBefore = String.Join(vbLf, {
                "[General]", "Name=テスト",
                "[Output]", "Mode=Simple",
                "[SimpleOutput]", "VBitrate=6000", "ABitrate=160", "StreamEncoder=ffmpeg_nvenc", "RecQuality=Stream",
                "[Video]", "BaseCX=1920", "BaseCY=1080", "OutputCX=1920", "OutputCY=1080", "FPSCommon=60",
                "ColorFormat=NV12", "ColorSpace=709", "ColorRange=Partial",
                "[Audio]", "SampleRate=48000", "ChannelSetup=Stereo"}) & vbLf
            Dim iniAfter = iniBefore.Replace("OutputCX=1920", "OutputCX=1280").Replace("OutputCY=1080", "OutputCY=720").
                Replace("FPSCommon=60", "FPSCommon=30").Replace("VBitrate=6000", "VBitrate=8000")
            Dim extracted = ObsSettingsSummary.ExtractKeyItems(iniBefore)
            Dim extractedMap = extracted.ToDictionary(Function(kv) kv.Key, Function(kv) kv.Value)
            Check("OBS項目抽出: 出力解像度", extractedMap("出力(スケーリング)解像度") = "1920x1080")
            Check("OBS項目抽出: 基本解像度", extractedMap("基本(キャンバス)解像度") = "1920x1080")
            Check("OBS項目抽出: FPS", extractedMap("FPS") = "60")
            Check("OBS項目抽出: 映像ビットレート", extractedMap("映像ビットレート(配信)") = "6000 kbps")
            Check("OBS項目抽出: エンコーダ", extractedMap("映像エンコーダ(配信)") = "ffmpeg_nvenc")
            Check("OBS項目抽出: 空テキストは0件", ObsSettingsSummary.ExtractKeyItems("").Count = 0)
            Dim iniChanges = ObsSettingsSummary.CompareIni(iniBefore, iniAfter, "basic\profiles\テスト\basic.ini")
            Dim changedNames = iniChanges.Select(Function(c) c.ItemName).ToList()
            Check("OBS比較: 変更は3件だけ", iniChanges.Count = 3)
            Check("OBS比較: 出力解像度の前後値",
                  iniChanges.Single(Function(c) c.ItemName = "出力(スケーリング)解像度").BeforeValue = "1920x1080" AndAlso
                  iniChanges.Single(Function(c) c.ItemName = "出力(スケーリング)解像度").AfterValue = "1280x720")
            Check("OBS比較: FPSの前後値",
                  iniChanges.Single(Function(c) c.ItemName = "FPS").BeforeValue = "60" AndAlso
                  iniChanges.Single(Function(c) c.ItemName = "FPS").AfterValue = "30")
            Check("OBS比較: 同じ項目は出ない",
                  Not changedNames.Contains("基本(キャンバス)解像度") AndAlso Not changedNames.Contains("映像エンコーダ(配信)"))
            Check("OBS比較: 同一テキストは変更なし", ObsSettingsSummary.CompareIni(iniBefore, iniBefore, "basic.ini").Count = 0)
            Check("OBS比較: 片方だけの項目は(未設定)",
                  ObsSettingsSummary.CompareIni("", iniBefore, "basic.ini").
                      All(Function(c) c.BeforeValue = "(未設定)"))
            ' 詳細モード (Advanced) の保存先セクションからも読める
            Dim iniAdvanced = String.Join(vbLf, {
                "[Output]", "Mode=Advanced",
                "[AdvOut]", "Encoder=obs_nvenc", "Track1Bitrate=9000",
                "[Video]", "FPSNum=60000", "FPSDen=1001"}) & vbLf
            Dim advancedMap = ObsSettingsSummary.ExtractKeyItems(iniAdvanced).
                ToDictionary(Function(kv) kv.Key, Function(kv) kv.Value)
            Check("OBS項目抽出: 詳細モードのエンコーダ", advancedMap("映像エンコーダ(配信)") = "obs_nvenc")
            Check("OBS項目抽出: 詳細モードのビットレート", advancedMap("映像ビットレート(配信)") = "9000 kbps")
            Check("OBS項目抽出: FPS分数形式", advancedMap("FPS") = "59.94")

            ' スナップショット経由の比較 (ダミーOBSフォルダのみ、実設定には触れない)
            Dim obsTarget = Path.Combine(root, "obs-dummy")
            Dim obsProfileDir = Path.Combine(obsTarget, "basic", "profiles", "テスト")
            Directory.CreateDirectory(obsProfileDir)
            File.WriteAllText(Path.Combine(obsProfileDir, "basic.ini"), iniBefore, New Text.UTF8Encoding(False))
            Dim obsSnap = SnapshotStore.CreateSnapshot(obsTarget, Path.Combine(root, "store-obs"), "OBS要約用")
            Check("OBS要約: basic.iniを検出", ObsSettingsSummary.FindBasicIniPaths(obsSnap).Count = 1)
            Check("OBS要約: 保存直後は変更なし", ObsSettingsSummary.CompareSnapshot(obsSnap, obsTarget).Count = 0)
            File.WriteAllText(Path.Combine(obsProfileDir, "basic.ini"), iniAfter, New Text.UTF8Encoding(False))
            Dim snapChanges = ObsSettingsSummary.CompareSnapshot(obsSnap, obsTarget)
            Check("OBS要約: スナップショット比較で3件", snapChanges.Count = 3)
            Check("OBS要約: スナップショット側ファイルは不変更",
                  SnapshotStore.ReadTextSafe(SnapshotStore.SnapshotFilePath(obsSnap, "basic\profiles\テスト\basic.ini")) = iniBefore)
            Dim summaryText = ObsSettingsSummary.FormatSummary(snapChanges, 1)
            Check("OBS要約: 対照表の見出しと行",
                  summaryText.Contains("項目名 | 変更前(保存時) | 変更後(現在)") AndAlso
                  summaryText.Contains("映像ビットレート(配信) | 6000 kbps | 8000 kbps"))
            Check("OBS要約: basic.iniなしの文言",
                  ObsSettingsSummary.FormatSummary(New List(Of ObsSettingChange)(), 0).Contains("見つからない"))
            Check("OBS要約: 変更なしの文言",
                  ObsSettingsSummary.FormatSummary(New List(Of ObsSettingChange)(), 1).Contains("変更はありません"))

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

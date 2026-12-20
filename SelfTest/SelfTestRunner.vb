Imports System.Collections.Generic
Imports System.IO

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

            Check("manifest保存後に一時ファイルが残らない",
                  Not File.Exists(Path.Combine(baseline.FolderPath, "manifest.json.tmp")))
            Dim brokenDir = Path.Combine(store, "broken-snapshot")
            Directory.CreateDirectory(brokenDir)
            File.WriteAllText(Path.Combine(brokenDir, "manifest.json"), "{broken", New Text.UTF8Encoding(False))
            Check("壊れたmanifestがあっても一覧が読める", SnapshotStore.ListSnapshots(store).Count >= 3)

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

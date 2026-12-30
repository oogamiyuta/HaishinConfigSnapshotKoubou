Imports System.Collections.Generic
Imports System.Drawing
Imports System.IO
Imports System.Windows.Forms

Public Class MainForm
    Inherits Form

    Private ReadOnly _targetBox As New TextBox()
    Private ReadOnly _storeBox As New TextBox()
    Private ReadOnly _labelBox As New TextBox()
    Private ReadOnly _memoBox As New TextBox()
    Private ReadOnly _baselineCheck As New CheckBox()
    Private ReadOnly _snapshotList As New ListView()
    Private ReadOnly _diffList As New ListView()
    Private ReadOnly _diffText As New TextBox()
    Private ReadOnly _status As New Label()
    Private _snapshots As New List(Of SnapshotInfo)()
    Private _diffs As New List(Of DiffEntry)()
    Private _mainSplit As SplitContainer
    Private _rightSplit As SplitContainer

    Public Sub New(Optional demoTarget As String = Nothing, Optional demoStore As String = Nothing)
        Text = Edition.AppName & " (" & Edition.EditionName & ")"
        Size = New Size(1100, 760)
        MinimumSize = New Size(900, 620)
        Font = New Font("Yu Gothic UI", 10)
        StartPosition = FormStartPosition.CenterScreen

        Dim top As New TableLayoutPanel With {.Dock = DockStyle.Top, .Height = 330, .ColumnCount = 4, .Padding = New Padding(10)}
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 130))
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100))
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))
        top.ColumnStyles.Add(New ColumnStyle(SizeType.Absolute, 150))

        AddRow(top, 0, "対象フォルダ", _targetBox)
        Dim obsButton As New Button With {.Text = "OBS設定を選ぶ", .Dock = DockStyle.Fill}
        AddHandler obsButton.Click, Sub() _targetBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "obs-studio")
        top.Controls.Add(obsButton, 2, 0)
        Dim browseTarget As New Button With {.Text = "参照...", .Dock = DockStyle.Fill}
        AddHandler browseTarget.Click, Sub() BrowseInto(_targetBox)
        top.Controls.Add(browseTarget, 3, 0)

        AddRow(top, 1, "保存先フォルダ", _storeBox)
        Dim browseStore As New Button With {.Text = "参照...", .Dock = DockStyle.Fill}
        AddHandler browseStore.Click, Sub() BrowseInto(_storeBox)
        top.Controls.Add(browseStore, 3, 1)

        AddRow(top, 2, "ラベル(メモ)", _labelBox)
        _labelBox.Text = "配信前"
        Dim createButton As New Button With {.Text = "スナップショット保存", .Dock = DockStyle.Fill, .Height = 36}
        AddHandler createButton.Click, AddressOf OnCreateSnapshot
        top.Controls.Add(createButton, 2, 2)
        Dim refreshButton As New Button With {.Text = "一覧を更新", .Dock = DockStyle.Fill}
        AddHandler refreshButton.Click, Sub() RefreshSnapshots()
        top.Controls.Add(refreshButton, 3, 2)

        AddRow(top, 3, "基準メモ", _memoBox)
        _baselineCheck.Text = "基準にする"
        _baselineCheck.Dock = DockStyle.Fill
        top.Controls.Add(_baselineCheck, 2, 3)
        Dim baselineButton As New Button With {.Text = "選択中へ基準/メモ反映", .Dock = DockStyle.Fill}
        AddHandler baselineButton.Click, AddressOf OnApplyBaseline
        top.Controls.Add(baselineButton, 3, 3)

        Dim note As New Label With {
            .Text = "無料版: 手動保存+一覧+差分表示(テキスト差分、配信キー等は自動マスク)+基準マーク/メモ。複数プロファイル・自動保存・選択復元・レポートは有料版です。元フォルダは変更しません。",
            .Dock = DockStyle.Fill, .AutoSize = False}
        top.Controls.Add(note, 0, 4)
        top.SetColumnSpan(note, 4)

        Dim archiveNote As New Label With {
            .Text = "ZIP受け渡し: 選択中のスナップショットをZIPで書き出し / ZIPを取り込む(取り込み前に内容と競合を必ずプレビュー表示し、黙って上書きしません)",
            .Dock = DockStyle.Fill, .AutoSize = False}
        top.Controls.Add(archiveNote, 0, 5)
        top.SetColumnSpan(archiveNote, 2)
        Dim exportButton As New Button With {.Text = "ZIPで書き出す", .Dock = DockStyle.Fill}
        AddHandler exportButton.Click, AddressOf OnExportZip
        top.Controls.Add(exportButton, 2, 5)
        Dim importButton As New Button With {.Text = "ZIPを取り込む...", .Dock = DockStyle.Fill}
        AddHandler importButton.Click, AddressOf OnImportZip
        top.Controls.Add(importButton, 3, 5)

        Dim htmlNote As New Label With {
            .Text = "差分レポート: 選択中のスナップショットと現在の設定の差分をHTMLで書き出し(配信トラブルの振り返り用。設定内容や秘密情報は含みません)",
            .Dock = DockStyle.Fill, .AutoSize = False}
        top.Controls.Add(htmlNote, 0, 6)
        top.SetColumnSpan(htmlNote, 2)
        Dim htmlButton As New Button With {.Text = "HTMLレポート書き出し", .Dock = DockStyle.Fill}
        AddHandler htmlButton.Click, AddressOf OnExportHtmlReport
        top.Controls.Add(htmlButton, 2, 6)
        top.SetColumnSpan(htmlButton, 2)
        Dim baselineCompareNote As New Label With {
            .Text = "基準との比較: 基準スナップショット(正常時の設定)と現在の設定の差分を、いつもの差分表示で確認します(基準は1件だけです)",
            .Dock = DockStyle.Fill, .AutoSize = False}
        top.Controls.Add(baselineCompareNote, 0, 7)
        top.SetColumnSpan(baselineCompareNote, 2)
        Dim compareBaselineButton As New Button With {.Text = "基準と比較", .Dock = DockStyle.Fill}
        AddHandler compareBaselineButton.Click, AddressOf OnCompareWithBaseline
        top.Controls.Add(compareBaselineButton, 2, 7)
        top.SetColumnSpan(compareBaselineButton, 2)

        Dim verifyNote As New Label With {
            .Text = "健全性チェック: 選択中のスナップショットの保存内容が壊れていないか、読み取り専用で確認します(現在の設定もスナップショットも変更しません)",
            .Dock = DockStyle.Fill, .AutoSize = False}
        top.Controls.Add(verifyNote, 0, 8)
        top.SetColumnSpan(verifyNote, 2)
        Dim verifyButton As New Button With {.Text = "健全性チェック", .Dock = DockStyle.Fill}
        AddHandler verifyButton.Click, AddressOf OnVerifySnapshot
        top.Controls.Add(verifyButton, 2, 8)
        top.SetColumnSpan(verifyButton, 2)
        For r = 0 To 8
            top.RowStyles.Add(New RowStyle(SizeType.Absolute, If(r = 4, 42, 36)))
        Next

        _mainSplit = New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Vertical, .SplitterDistance = 380}
        _snapshotList.Dock = DockStyle.Fill
        _snapshotList.View = View.Details
        _snapshotList.FullRowSelect = True
        _snapshotList.Columns.Add("保存日時 / ラベル", 360)
        AddHandler _snapshotList.SelectedIndexChanged, Sub() ShowDiff()
        _mainSplit.Panel1.Controls.Add(_snapshotList)

        _rightSplit = New SplitContainer With {.Dock = DockStyle.Fill, .Orientation = Orientation.Horizontal, .SplitterDistance = 260}
        _diffList.Dock = DockStyle.Fill
        _diffList.View = View.Details
        _diffList.FullRowSelect = True
        _diffList.Columns.Add("状態", 130)
        _diffList.Columns.Add("ファイル(相対パス)", 420)
        _diffList.Columns.Add("保存時", 90)
        _diffList.Columns.Add("現在", 90)
        AddHandler _diffList.SelectedIndexChanged, Sub() ShowTextDiff()
        _rightSplit.Panel1.Controls.Add(_diffList)
        _diffText.Dock = DockStyle.Fill
        _diffText.Multiline = True
        _diffText.ReadOnly = True
        _diffText.ScrollBars = ScrollBars.Both
        _diffText.Font = New Font("Consolas", 9.5)
        _diffText.Text = "スナップショットを選ぶと、現在の設定との差分を表示します。変更行を選ぶとテキスト差分(- 保存時 / + 現在)が出ます。"
        _rightSplit.Panel2.Controls.Add(_diffText)
        _mainSplit.Panel2.Controls.Add(_rightSplit)

        _status.Dock = DockStyle.Bottom
        _status.Height = 28
        _status.Text = "準備完了"

        Controls.Add(_mainSplit)
        Controls.Add(top)
        Controls.Add(_status)

        _storeBox.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "配信設定スナップショット")
        If demoTarget IsNot Nothing Then _targetBox.Text = demoTarget
        If demoStore IsNot Nothing Then _storeBox.Text = demoStore
        AddHandler Shown, Sub()
                              _mainSplit.SplitterDistance = CInt(ClientSize.Width * 0.36)
                              _rightSplit.SplitterDistance = CInt(_rightSplit.Height * 0.55)
                              RefreshSnapshots()
                              If _snapshotList.Items.Count > 0 Then
                                  _snapshotList.Items(0).Selected = True
                                  ShowDiff()
                                  For Each item As ListViewItem In _diffList.Items
                                      If item.Text = "変更" Then
                                          item.Selected = True
                                          ShowTextDiff()
                                          Exit For
                                      End If
                                  Next
                              End If
                          End Sub
    End Sub

    Private Sub AddRow(panel As TableLayoutPanel, row As Integer, caption As String, box As TextBox)
        panel.Controls.Add(New Label With {.Text = caption, .Dock = DockStyle.Fill, .TextAlign = ContentAlignment.MiddleLeft}, 0, row)
        box.Dock = DockStyle.Fill
        panel.Controls.Add(box, 1, row)
    End Sub

    Private Sub BrowseInto(box As TextBox)
        Using dialog As New FolderBrowserDialog()
            If Directory.Exists(box.Text) Then dialog.SelectedPath = box.Text
            If dialog.ShowDialog(Me) = DialogResult.OK Then box.Text = dialog.SelectedPath
        End Using
    End Sub

    Private Sub OnCreateSnapshot(sender As Object, e As EventArgs)
        Try
            Dim snap = SnapshotStore.CreateSnapshot(_targetBox.Text.Trim(), _storeBox.Text.Trim(), _labelBox.Text,
                                                    _baselineCheck.Checked, _memoBox.Text)
            _status.Text = "保存しました: " & snap.DisplayName &
                           If(snap.Manifest.Skipped.Count > 0, " (対象外 " & snap.Manifest.Skipped.Count.ToString() & "件)", "")
            RefreshSnapshots()
        Catch ex As Exception
            MessageBox.Show(Me, ex.Message, "保存できませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    Private Sub OnApplyBaseline(sender As Object, e As EventArgs)
        Dim snap = SelectedSnapshot()
        If snap Is Nothing Then
            MessageBox.Show(Me, "基準マークを付けるスナップショットを選んでください。", "基準マーク",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Try
            SnapshotStore.SetBaselineAndMemo(snap, _baselineCheck.Checked, _memoBox.Text)
            Dim index = _snapshotList.SelectedIndices(0)
            RefreshSnapshots()
            If index < _snapshotList.Items.Count Then _snapshotList.Items(index).Selected = True
            _status.Text = "基準/メモを反映しました: " & snap.DisplayName
        Catch ex As Exception
            MessageBox.Show(Me, ex.Message, "反映できませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning)
        End Try
    End Sub

    ''' <summary>基準スナップショットと現在の設定を比較し、既存の差分表示へ出す(hub380)。</summary>
    Private Sub OnCompareWithBaseline(sender As Object, e As EventArgs)
        RefreshSnapshots()
        Dim baseline = SnapshotStore.FindBaseline(_storeBox.Text.Trim())
        If baseline Is Nothing Then
            MessageBox.Show(Me, SnapshotStore.NoBaselineMessage, "基準と比較",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            _status.Text = "基準スナップショットが設定されていません"
            Return
        End If
        If Not Directory.Exists(_targetBox.Text.Trim()) Then
            MessageBox.Show(Me, "対象フォルダが見つかりません。対象フォルダを選んでください。", "基準と比較",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim index = -1
        For i = 0 To _snapshots.Count - 1
            If String.Equals(_snapshots(i).FolderPath, baseline.FolderPath, StringComparison.OrdinalIgnoreCase) Then index = i : Exit For
        Next
        If index < 0 Then
            MessageBox.Show(Me, SnapshotStore.NoBaselineMessage, "基準と比較",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        _snapshotList.Items(index).Selected = True
        ShowDiff()
        Dim changed = _diffs.Where(Function(d) d.Kind <> DiffKind.Same).Count()
        _status.Text = "基準と比較: " & baseline.DisplayName & " / 差分 " & changed.ToString() & "件"
    End Sub

    Private Sub OnExportZip(sender As Object, e As EventArgs)
        Dim snap = SelectedSnapshot()
        If snap Is Nothing Then
            MessageBox.Show(Me, "書き出すスナップショットを選んでください。", "ZIP書き出し",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New SaveFileDialog()
            dialog.Filter = "ZIPファイル (*.zip)|*.zip"
            dialog.FileName = SnapshotStore.SanitizeLabel(snap.Manifest.Label) & "_" &
                              snap.Manifest.CreatedAt.Replace(":", "").Replace(" ", "_").Replace("-", "") & ".zip"
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                Dim manifest = SnapshotArchive.ExportSnapshot(snap, dialog.FileName)
                _status.Text = "ZIPに書き出しました: " & dialog.FileName & " (" & manifest.Files.Count.ToString() & "ファイル)"
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, "書き出せませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Using
    End Sub

    ''' <summary>現在の差分表示結果をHTMLレポートとして書き出す (hub322)。</summary>
    Private Sub OnExportHtmlReport(sender As Object, e As EventArgs)
        Dim snap = SelectedSnapshot()
        If snap Is Nothing Then
            MessageBox.Show(Me, "書き出すスナップショットを選んでください。", "HTMLレポート書き出し",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim targetDir = _targetBox.Text.Trim()
        If Not Directory.Exists(targetDir) Then
            MessageBox.Show(Me, "対象フォルダが見つかりません。対象フォルダを選んでから書き出してください。", "HTMLレポート書き出し",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        ShowDiff()
        If _diffs Is Nothing Then Return
        Using dialog As New SaveFileDialog()
            dialog.Filter = "HTMLファイル (*.html)|*.html"
            dialog.FileName = "diff-report_" &
                              SnapshotStore.SanitizeLabel(snap.Manifest.Label) & "_" &
                              snap.Manifest.CreatedAt.Replace(":", "").Replace(" ", "_").Replace("-", "") & ".html"
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                If DiffHtmlReport.ExportHtml(snap, _diffs, dialog.FileName) Then
                    _status.Text = "HTMLレポートを書き出しました: " & dialog.FileName &
                                   " (" & _diffs.Count.ToString() & "ファイル)"
                Else
                    MessageBox.Show(Me, "HTMLレポートを書き出せませんでした。詳細はクラッシュログを確認してください。",
                                    "書き出せませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End If
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, "書き出せませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Using
    End Sub

    Private Sub OnImportZip(sender As Object, e As EventArgs)
        Dim targetDir = _targetBox.Text.Trim()
        If String.IsNullOrWhiteSpace(targetDir) Then
            MessageBox.Show(Me, "取り込み先の対象フォルダを先に入力してください。", "ZIP取り込み",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Using dialog As New OpenFileDialog()
            dialog.Filter = "ZIPファイル (*.zip)|*.zip"
            If dialog.ShowDialog(Me) <> DialogResult.OK Then Return
            Try
                ' まずプレビューだけ作る(この時点では対象フォルダへ一切書き込まない)
                Dim preview = SnapshotArchive.BuildImportPreview(dialog.FileName, targetDir)
                Using form As New ImportPreviewForm(preview)
                    If form.ShowDialog(Me) <> DialogResult.OK Then
                        _status.Text = "ZIP取り込みをやめました(対象フォルダは変更していません)"
                        Return
                    End If
                    If form.OverwriteConflicts AndAlso Directory.Exists(targetDir) Then
                        ' 上書き前に現在の状態をスナップショット保存して戻せるようにする
                        SnapshotStore.CreateSnapshot(targetDir, _storeBox.Text.Trim(), "ZIP取り込み前バックアップ")
                    End If
                    Dim result = SnapshotArchive.ApplyImport(preview, form.OverwriteConflicts)
                    _status.Text = "ZIPを取り込みました: 書き込み " & result.Written.ToString() & "件 / 同一で省略 " &
                                   result.SkippedSame.ToString() & "件 / 競合を省略 " & result.SkippedConflicts.ToString() & "件"
                    RefreshSnapshots()
                    ShowDiff()
                End Using
            Catch ex As Exception
                MessageBox.Show(Me, ex.Message, "取り込めませんでした", MessageBoxButtons.OK, MessageBoxIcon.Warning)
            End Try
        End Using
    End Sub

    ''' <summary>選択中スナップショットの健全性チェック (hub344、読み取り専用)。</summary>
    Private Sub OnVerifySnapshot(sender As Object, e As EventArgs)
        Dim snap = SelectedSnapshot()
        If snap Is Nothing Then
            MessageBox.Show(Me, "チェックするスナップショットを選んでください。", "健全性チェック",
                            MessageBoxButtons.OK, MessageBoxIcon.Information)
            Return
        End If
        Dim result = SnapshotHealthCheck.Verify(snap)
        _diffText.Text = SnapshotHealthCheck.FormatSummary(snap, result).Replace(vbLf, vbCrLf)
        _status.Text = "健全性チェック: " & result.FileCount.ToString() & "ファイル中 " &
                       result.HealthyCount.ToString() & "件正常 / エラー " & result.ErrorFiles.Count.ToString() & "件"
    End Sub

    Private Sub RefreshSnapshots()
        _snapshots = SnapshotStore.ListSnapshots(_storeBox.Text.Trim())
        _snapshotList.Items.Clear()
        For Each snap In _snapshots
            _snapshotList.Items.Add(New ListViewItem(snap.DisplayName))
        Next
        _status.Text = "スナップショット " & _snapshots.Count.ToString() & "件"
    End Sub

    Private Function SelectedSnapshot() As SnapshotInfo
        If _snapshotList.SelectedIndices.Count = 0 Then Return Nothing
        Return _snapshots(_snapshotList.SelectedIndices(0))
    End Function

    Private Sub ShowDiff()
        Dim snap = SelectedSnapshot()
        _diffList.Items.Clear()
        _diffs = New List(Of DiffEntry)()
        If snap Is Nothing Then Return
        _baselineCheck.Checked = snap.Manifest.IsBaseline
        _memoBox.Text = snap.Manifest.Memo
        If Not Directory.Exists(_targetBox.Text.Trim()) Then
            _diffText.Text = "対象フォルダが見つかりません。対象フォルダを選んでください。"
            Return
        End If
        _diffs = DiffEngine.Compare(snap, _targetBox.Text.Trim())
        For Each diff In _diffs
            Dim item As New ListViewItem(diff.KindText)
            item.SubItems.Add(diff.RelativePath)
            item.SubItems.Add(If(diff.SnapshotSize < 0, "-", diff.SnapshotSize.ToString("#,##0")))
            item.SubItems.Add(If(diff.CurrentSize < 0, "-", diff.CurrentSize.ToString("#,##0")))
            Select Case diff.Kind
                Case DiffKind.Changed : item.BackColor = Color.FromArgb(255, 243, 205)
                Case DiffKind.AddedInCurrent : item.BackColor = Color.FromArgb(212, 237, 218)
                Case DiffKind.OnlyInSnapshot : item.BackColor = Color.FromArgb(248, 215, 218)
            End Select
            _diffList.Items.Add(item)
        Next
        Dim changed = _diffs.Where(Function(d) d.Kind <> DiffKind.Same).Count()
        _status.Text = snap.DisplayName & " / 差分 " & changed.ToString() & "件"
        ' hub353: OBS主要項目 (解像度・FPS・ビットレート等) の変更前後を対照表で要約する (読み取り専用)
        Dim obsSummary = ObsSettingsSummary.FormatSummary(
            ObsSettingsSummary.CompareSnapshot(snap, _targetBox.Text.Trim()),
            ObsSettingsSummary.FindBasicIniPaths(snap).Count)
        _diffText.Text = EnvironmentCollector.Summarize(snap.Manifest.Environment).Replace(vbLf, vbCrLf) & vbCrLf & vbCrLf &
                         obsSummary.Replace(vbLf, vbCrLf) & vbCrLf & vbCrLf &
                         "変更行を選ぶとテキスト差分(- 保存時 / + 現在)が出ます。"
    End Sub

    Private Sub ShowTextDiff()
        Dim snap = SelectedSnapshot()
        If snap Is Nothing OrElse _diffList.SelectedIndices.Count = 0 Then Return
        Dim diff = _diffs(_diffList.SelectedIndices(0))
        If Not SnapshotStore.IsTextFile(diff.RelativePath) Then
            _diffText.Text = diff.RelativePath & " はテキスト形式ではないため、サイズとハッシュの差分だけ表示します。" & vbLf &
                             "状態: " & diff.KindText
            Return
        End If
        _diffText.Text = "--- 保存時 / +++ 現在  " & diff.RelativePath & vbCrLf &
                         DiffEngine.TextDiff(SnapshotStore.SnapshotFilePath(snap, diff.RelativePath),
                                             Path.Combine(_targetBox.Text.Trim(), diff.RelativePath)).Replace(vbLf, vbCrLf)
    End Sub
End Class

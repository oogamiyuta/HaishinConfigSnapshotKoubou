Imports System.Drawing
Imports System.Windows.Forms

''' <summary>
''' ZIP取り込みのプレビュー画面。内容と競合を必ず先に表示し、
''' 競合の上書きはチェック+確認ダイアログの明示操作でのみ許可する。
''' </summary>
Public Class ImportPreviewForm
    Inherits Form

    Public ReadOnly Property Preview As SnapshotArchive.ImportPreview
    Public ReadOnly Property OverwriteConflicts As Boolean
        Get
            Return _overwriteCheck.Checked
        End Get
    End Property

    Private ReadOnly _overwriteCheck As New CheckBox()
    Private ReadOnly _importButton As New Button()

    Public Sub New(preview As SnapshotArchive.ImportPreview)
        Me.Preview = preview
        Text = "ZIP取り込みプレビュー(まだ取り込んでいません)"
        Size = New Size(760, 520)
        MinimumSize = New Size(620, 420)
        Font = New Font("Yu Gothic UI", 10)
        StartPosition = FormStartPosition.CenterParent

        Dim header As New Label With {
            .Dock = DockStyle.Top, .Height = 74, .Padding = New Padding(10),
            .Text = "スナップショット: " & preview.Manifest.CreatedAt & "  " & preview.Manifest.Label &
                    If(preview.Manifest.IsBaseline, "  [基準]", "") & vbCrLf &
                    "対象フォルダ: " & preview.TargetDir & vbCrLf &
                    "新規 " & preview.NewCount.ToString() & "件 / 同一 " & preview.SameCount.ToString() &
                    "件 / 競合 " & preview.ConflictCount.ToString() & "件 / 破損 " & preview.CorruptCount.ToString() & "件" &
                    If(preview.CorruptCount > 0, vbCrLf & "破損/不正なファイルがあるため取り込めません。", "")}
        Controls.Add(header)

        Dim list As New ListView With {.Dock = DockStyle.Fill, .View = View.Details, .FullRowSelect = True}
        list.Columns.Add("状態", 190)
        list.Columns.Add("ファイル(相対パス)", 400)
        list.Columns.Add("サイズ", 100)
        For Each item In preview.Items
            Dim row As New ListViewItem(item.StatusText)
            row.SubItems.Add(item.RelativePath)
            row.SubItems.Add(item.Size.ToString("#,##0"))
            Select Case item.Status
                Case SnapshotArchive.ImportItemStatus.Conflict : row.BackColor = Color.FromArgb(255, 243, 205)
                Case SnapshotArchive.ImportItemStatus.Corrupt : row.BackColor = Color.FromArgb(248, 215, 218)
                Case SnapshotArchive.ImportItemStatus.NewFile : row.BackColor = Color.FromArgb(212, 237, 218)
            End Select
            list.Items.Add(row)
        Next
        Controls.Add(list)

        Dim bottom As New Panel With {.Dock = DockStyle.Bottom, .Height = 92, .Padding = New Padding(10)}
        _overwriteCheck.Text = "競合するファイルを上書きする(取り込み前に、現在の対象フォルダをスナップショット保存します)"
        _overwriteCheck.Dock = DockStyle.Top
        _overwriteCheck.AutoSize = True
        _overwriteCheck.Enabled = preview.ConflictCount > 0
        bottom.Controls.Add(_overwriteCheck)
        Dim note As New Label With {
            .Text = "チェックしない場合、競合ファイルは上書きせず飛ばします。黙って上書きすることはありません。",
            .Dock = DockStyle.Top, .Height = 22}
        bottom.Controls.Add(note)
        note.BringToFront()
        _overwriteCheck.BringToFront()

        _importButton.Text = "この内容で取り込む"
        _importButton.Location = New Point(10, 56)
        _importButton.Size = New Size(180, 30)
        _importButton.Enabled = preview.CorruptCount = 0
        AddHandler _importButton.Click, AddressOf OnImportClick
        bottom.Controls.Add(_importButton)
        Dim cancelButton As New Button With {.Text = "やめる", .Location = New Point(200, 56), .Size = New Size(110, 30),
                                              .DialogResult = DialogResult.Cancel}
        bottom.Controls.Add(cancelButton)
        CancelButton = cancelButton
        Controls.Add(bottom)
        bottom.BringToFront()
        list.BringToFront()
        header.BringToFront()
    End Sub

    Private Sub OnImportClick(sender As Object, e As EventArgs)
        If _overwriteCheck.Checked Then
            Dim answer = MessageBox.Show(Me,
                "競合する " & Preview.ConflictCount.ToString() & "件のファイルを、ZIPの内容で上書きします。" & vbCrLf &
                "取り込み前に現在の対象フォルダをスナップショット保存するので、後から差分確認できます。" & vbCrLf &
                "上書きして取り込みますか?",
                "競合の上書き確認", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
            If answer <> DialogResult.Yes Then Return
        End If
        DialogResult = DialogResult.OK
        Close()
    End Sub
End Class

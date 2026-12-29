Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO

''' <summary>OBS主要項目1件の変更前後 (hub353)。</summary>
Public Class ObsSettingChange
    Public Property ItemName As String = ""
    Public Property BeforeValue As String = ""
    Public Property AfterValue As String = ""
    ''' <summary>対象ファイルの相対パス (basic.ini の場所)。</summary>
    Public Property RelativePath As String = ""
End Class

''' <summary>
''' hub353: OBSプロファイルの基本設定ファイル (basic.ini) から主要項目
''' (出力解像度、FPS、映像ビットレート、エンコーダ等) を読み取り、
''' スナップショット (保存時) と現在とで値が異なる項目だけを対照表にする。
''' 読み取り専用で、設定ファイルは一切書き換えない。
''' 取り出すのは主要項目のホワイトリストだけなので、配信キー等の秘密情報は含めない。
''' </summary>
Public Module ObsSettingsSummary

    Private Const NotSetText As String = "(未設定)"

    ''' <summary>INIテキストを セクション名 -> (キー -> 値) に分解する (テスト可能な純関数)。</summary>
    Public Function ParseIni(text As String) As Dictionary(Of String, Dictionary(Of String, String))
        Dim sections As New Dictionary(Of String, Dictionary(Of String, String))(StringComparer.OrdinalIgnoreCase)
        If String.IsNullOrEmpty(text) Then Return sections
        Dim current As Dictionary(Of String, String) = Nothing
        For Each rawLine In text.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf).Split(vbLf(0))
            Dim line = rawLine.Trim()
            If line = "" OrElse line.StartsWith(";") OrElse line.StartsWith("#") Then Continue For
            If line.StartsWith("[") AndAlso line.EndsWith("]") Then
                Dim name = line.Substring(1, line.Length - 2).Trim()
                If Not sections.TryGetValue(name, current) Then
                    current = New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
                    sections(name) = current
                End If
                Continue For
            End If
            Dim eq = line.IndexOf("="c)
            If eq <= 0 OrElse current Is Nothing Then Continue For
            current(line.Substring(0, eq).Trim()) = line.Substring(eq + 1).Trim()
        Next
        Return sections
    End Function

    Private Function GetIniValue(sections As Dictionary(Of String, Dictionary(Of String, String)),
                                 section As String, key As String) As String
        Dim sec As Dictionary(Of String, String) = Nothing
        If Not sections.TryGetValue(section, sec) Then Return ""
        Dim value As String = Nothing
        Return If(sec.TryGetValue(key, value), value, "")
    End Function

    Private Sub AddItem(items As List(Of KeyValuePair(Of String, String)), name As String, value As String)
        If Not String.IsNullOrEmpty(value) Then items.Add(New KeyValuePair(Of String, String)(name, value))
    End Sub

    Private Function WithUnit(value As String, unit As String) As String
        Dim parsed As Long
        If Long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, parsed) Then
            Return parsed.ToString(CultureInfo.InvariantCulture) & unit
        End If
        Return value
    End Function

    ''' <summary>
    ''' basic.ini のテキストから主要項目を固定順で取り出す。
    ''' 値が無い項目は含めない (テスト可能な純関数)。
    ''' </summary>
    Public Function ExtractKeyItems(iniText As String) As List(Of KeyValuePair(Of String, String))
        Dim items As New List(Of KeyValuePair(Of String, String))()
        Dim sections = ParseIni(iniText)

        Dim mode = GetIniValue(sections, "Output", "Mode")
        AddItem(items, "出力モード", mode)

        Dim baseCx = GetIniValue(sections, "Video", "BaseCX")
        Dim baseCy = GetIniValue(sections, "Video", "BaseCY")
        If baseCx <> "" AndAlso baseCy <> "" Then
            AddItem(items, "基本(キャンバス)解像度", baseCx & "x" & baseCy)
        End If
        Dim outCx = GetIniValue(sections, "Video", "OutputCX")
        Dim outCy = GetIniValue(sections, "Video", "OutputCY")
        If outCx <> "" AndAlso outCy <> "" Then
            AddItem(items, "出力(スケーリング)解像度", outCx & "x" & outCy)
        End If

        Dim fps = GetIniValue(sections, "Video", "FPSCommon")
        If fps = "" Then fps = GetIniValue(sections, "Video", "FPSInt")
        If fps = "" Then
            Dim fpsNum As Double, fpsDen As Double
            If Double.TryParse(GetIniValue(sections, "Video", "FPSNum"), NumberStyles.Float,
                               CultureInfo.InvariantCulture, fpsNum) AndAlso
               Double.TryParse(GetIniValue(sections, "Video", "FPSDen"), NumberStyles.Float,
                               CultureInfo.InvariantCulture, fpsDen) AndAlso fpsDen <> 0 Then
                fps = (fpsNum / fpsDen).ToString("0.###", CultureInfo.InvariantCulture)
            End If
        End If
        AddItem(items, "FPS", fps)

        ' 配信エンコーダとビットレートは出力モードで保存先セクションが変わる
        Dim isAdvanced = String.Equals(mode, "Advanced", StringComparison.OrdinalIgnoreCase)
        Dim encoder = If(isAdvanced, GetIniValue(sections, "AdvOut", "Encoder"),
                         GetIniValue(sections, "SimpleOutput", "StreamEncoder"))
        If encoder = "" Then
            encoder = If(isAdvanced, GetIniValue(sections, "SimpleOutput", "StreamEncoder"),
                         GetIniValue(sections, "AdvOut", "Encoder"))
        End If
        AddItem(items, "映像エンコーダ(配信)", encoder)

        Dim vBitrate = If(isAdvanced, GetIniValue(sections, "AdvOut", "Track1Bitrate"),
                          GetIniValue(sections, "SimpleOutput", "VBitrate"))
        If vBitrate = "" Then
            vBitrate = If(isAdvanced, GetIniValue(sections, "SimpleOutput", "VBitrate"),
                          GetIniValue(sections, "AdvOut", "Track1Bitrate"))
        End If
        If vBitrate <> "" Then AddItem(items, "映像ビットレート(配信)", WithUnit(vBitrate, " kbps"))

        Dim aBitrate = GetIniValue(sections, "SimpleOutput", "ABitrate")
        If aBitrate <> "" Then AddItem(items, "音声ビットレート(配信)", WithUnit(aBitrate, " kbps"))

        AddItem(items, "録画品質", GetIniValue(sections, "SimpleOutput", "RecQuality"))
        AddItem(items, "録画エンコーダ", GetIniValue(sections, "SimpleOutput", "RecEncoder"))

        Dim sampleRate = GetIniValue(sections, "Audio", "SampleRate")
        If sampleRate <> "" Then AddItem(items, "サンプリングレート", WithUnit(sampleRate, " Hz"))
        AddItem(items, "チャンネル", GetIniValue(sections, "Audio", "ChannelSetup"))

        AddItem(items, "カラーフォーマット", GetIniValue(sections, "Video", "ColorFormat"))
        AddItem(items, "カラー空間", GetIniValue(sections, "Video", "ColorSpace"))
        AddItem(items, "カラー範囲", GetIniValue(sections, "Video", "ColorRange"))
        Return items
    End Function

    ''' <summary>
    ''' 2つの basic.ini テキストを比べ、値が異なる主要項目だけを返す (テスト可能な純関数)。
    ''' 片方にしか無い項目は反対側を (未設定) として変更扱いにする。
    ''' </summary>
    Public Function CompareIni(beforeText As String, afterText As String, relativePath As String) As List(Of ObsSettingChange)
        Dim beforeItems = ExtractKeyItems(beforeText)
        Dim afterItems = ExtractKeyItems(afterText)
        Dim beforeMap = beforeItems.ToDictionary(Function(kv) kv.Key, Function(kv) kv.Value, StringComparer.OrdinalIgnoreCase)
        Dim afterMap = afterItems.ToDictionary(Function(kv) kv.Key, Function(kv) kv.Value, StringComparer.OrdinalIgnoreCase)
        Dim orderedNames As New List(Of String)()
        For Each kv In beforeItems.Concat(afterItems)
            If Not orderedNames.Contains(kv.Key) Then orderedNames.Add(kv.Key)
        Next
        Dim result As New List(Of ObsSettingChange)()
        For Each name In orderedNames
            Dim beforeValue = If(beforeMap.ContainsKey(name), beforeMap(name), NotSetText)
            Dim afterValue = If(afterMap.ContainsKey(name), afterMap(name), NotSetText)
            If beforeValue <> afterValue Then
                result.Add(New ObsSettingChange With {
                    .ItemName = name, .BeforeValue = beforeValue,
                    .AfterValue = afterValue, .RelativePath = relativePath})
            End If
        Next
        Return result
    End Function

    ''' <summary>スナップショット内に記録された basic.ini の相対パス一覧。</summary>
    Public Function FindBasicIniPaths(snapshot As SnapshotInfo) As List(Of String)
        Dim result As New List(Of String)()
        If snapshot Is Nothing Then Return result
        For Each entry In snapshot.Manifest.Files
            If Path.GetFileName(entry.RelativePath).Equals("basic.ini", StringComparison.OrdinalIgnoreCase) Then
                result.Add(entry.RelativePath)
            End If
        Next
        result.Sort(StringComparer.OrdinalIgnoreCase)
        Return result
    End Function

    ''' <summary>
    ''' スナップショット (保存時) と現在の対象フォルダの basic.ini を比べ、
    ''' 値が異なる主要項目だけを返す。読み取り専用 (どちらのファイルも変更しない)。
    ''' </summary>
    Public Function CompareSnapshot(snapshot As SnapshotInfo, targetDir As String) As List(Of ObsSettingChange)
        Dim result As New List(Of ObsSettingChange)()
        If snapshot Is Nothing Then Return result
        For Each relativePath In FindBasicIniPaths(snapshot)
            Dim beforeText = ""
            Dim snapshotPath = SnapshotStore.SnapshotFilePath(snapshot, relativePath)
            If File.Exists(snapshotPath) Then beforeText = SnapshotStore.ReadTextSafe(snapshotPath)
            Dim afterText = ""
            Dim currentPath = Path.Combine(targetDir, relativePath)
            If File.Exists(currentPath) Then afterText = SnapshotStore.ReadTextSafe(currentPath)
            result.AddRange(CompareIni(beforeText, afterText, relativePath))
        Next
        Return result
    End Function

    ''' <summary>画面表示用の対照表テキスト (項目名 / 変更前 / 変更後)。</summary>
    Public Function FormatSummary(changes As List(Of ObsSettingChange), basicIniCount As Integer) As String
        If basicIniCount = 0 Then
            Return "OBS主要項目の変更要約: basic.ini が見つからないため要約表示できません"
        End If
        Dim sb As New Text.StringBuilder()
        sb.AppendLine("OBS主要項目の変更要約 (basic.ini、変更があった項目のみ)")
        If changes Is Nothing OrElse changes.Count = 0 Then
            sb.AppendLine("主要項目に変更はありません")
            Return sb.ToString().TrimEnd()
        End If
        Dim currentPath As String = Nothing
        For Each change In changes
            If change.RelativePath <> currentPath Then
                currentPath = change.RelativePath
                sb.AppendLine("対象: " & currentPath)
                sb.AppendLine("項目名 | 変更前(保存時) | 変更後(現在)")
            End If
            sb.AppendLine(change.ItemName & " | " & change.BeforeValue & " | " & change.AfterValue)
        Next
        Return sb.ToString().TrimEnd()
    End Function
End Module

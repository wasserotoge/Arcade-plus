# 外置工具（External Tools）

把 `.lua` 或 `.js` 腳本放進 Arcade-plus 執行檔旁的 `Tools/` 資料夾，就能在編輯器裡當工具執行。腳本格式和 API 與 Arcade-One 相容，Arcade-One 的 `Tools/yyyr.lua`、`Tools/yyyr.js` 可以直接使用。

開啟方式有兩種：
- 按快捷鍵 `T`（快捷鍵名稱 `External Tools`）
- 右鍵選單（marking menu）中的「外置工具」

對話框裡可以：
- 選擇工具、填寫參數，按「执行」
- 參數名稱含「时间」或 `timing` 的欄位旁有「选取」按鈕，按下後在軌道上點一下，就會填入該處的譜面時間
- 「重新载入」重新讀取腳本，「打开文件夹」開啟 `Tools/`

一次執行對譜面做的所有變更會合併成**一個**指令，按一次 `Ctrl+Z` 就能整批撤銷。腳本回傳的字串會顯示在結果欄。

## 腳本格式

所有參數都以字串傳入。回傳字串會顯示給使用者，不回傳也可以。

### Lua（MoonSharp，Lua 5.2）

```lua
ToolsProviders = {"MyTool"}            -- 函式名稱
ToolsNames = {"我的工具"}               -- 顯示名稱
MyTool_Params = {"起始时间", "数量"}
MyTool_ParamsValue = {"0", "4"}        -- 預設值

function MyTool(start, count)
	start = Flat.ToFloat(start)
	for i = 0, Flat.ToFloat(count) - 1 do
		local tap = NewArcEvent(EventType.Tap)
		tap.Timing = start + i * 100
		tap.Track = i % 4 + 1
		AddArcEvent(tap)
	end
	return "完成"
end
```

### JavaScript（Jint，ES6 以上語法）

```js
function OnLoad() {
	return {
		providers: ["my_tool"],
		info: { my_tool: { name: "我的工具", params: ["分割数"], params_value: { "分割数": "4" } } }
	};
}
function my_tool(divide) {
	var notes = GetSelectedNotes();
	if (notes.length != 1 || !(notes[0] instanceof ArcArc)) return "请选择一个 Arc";
	// ...
}
```

## API

| 名稱 | 說明 |
|---|---|
| `NewArcEvent(EventType.X)` | 建立新事件，X 可以是 `Timing` `Tap` `Hold` `Arc` `ArcTap` `Camera` `SceneControl`。JS 也可以用 `new ArcArc()` 等寫法 |
| `AddArcEvent(e)` / `RemoveArcEvent(e)` | 加入或刪除事件 |
| `GetSelectedNotes()` | 目前選取的物件（陣列；Lua 是 table） |
| `GetNotesInRange(a, b)` | 與 [a, b] 重疊的 tap、hold、arc、arctap |
| `GetEventsInRange(a, b)` | 同上，另外包含 timing 和 camera |
| `GetCurrentProject()` | `Title` `Artist` `BaseBpm` `CurrentDifficulty` `Difficulties2[i].Rating` `SkinValues["Side"/"Track"/"Theme"/"Note"]` `SkinBackground` |
| `GetCurrentProjectFolder()`、`GetSideFromTrack(track)` | 專案資料夾路徑；side 編號（0 光、1 對立、2 消色、3 殸界） |
| `Ease.Easing(type, start, end, p)` | [easings.net](https://easings.net/) 的緩動函數，例如 `InOutSine`、`OutBack`。type 不存在時回傳 -1 |
| `Ease.Linear(start, end, p)` | 線性插值 |
| `Flat.ToFloat(s)` | 字串轉數字 |
| `Flat.Rand(a, b)` | a 到 b 之間的隨機整數（含兩端） |
| `Flat.ReadFile(path)` / `Flat.WriteFile(path, text)` | 讀寫檔案；相對路徑以專案資料夾為基準 |
| `Flat.pow`、`Flat.sqrt` | 次方、平方根 |
| `ArcLineType.B/S/Si/So/SiSi/SiSo/SoSi/SoSo` | Arc 的曲線形狀 |

讀到的既有物件可以直接修改屬性，執行結束後會套用到譜面。各事件的欄位：

- 共通：`Timing`、`TimingGroup`（0 = 預設組）、`Type`
- Tap：`Track`
- Hold：`EndTiming`、`Track`
- Arc：
  - `EndTiming`、`XStart`、`XEnd`、`YStart`、`YEnd`、`Color`
  - `LineType`：曲線形狀，沿用 Arcade-One 的命名
  - `IsVoid`、`Designant`、`Effect`
  - `ArcTaps`；`AddArcTap(timing)` 可在 arc 上新增 arctap
- ArcTap：
  - `Arc`
  - `X`、`Y`：`Arc` 為空時，會建立一個獨立的 ArcTap（1ms 的黑線 arc），和點立得的 SingleArcTap 模式相同
- Timing：`Bpm`、`BeatsPerLine`
- Camera：`MoveX/Y/Z`、`RotateX/Y/Z`、`CameraType`（`l` `qi` `qo` `s` `reset`）、`Duration`

不支援的部分：新增或刪除 SceneControl。JS 腳本執行超過 30 秒會被中止。

# 自訂 scenecontrol 腳本

Arcade-plus 不認識的 scenecontrol 類型，可以交給 Lua 或 JavaScript 腳本處理。腳本能建立圖片、文字和色塊，也能調整軌道顏色和透明度，以及背景、分數、連擊數的透明度。

```
scenecontrol(20000,arcahvdistort,500.00,1);
```

讀到上面這行時，Arcade-plus 依序找下列檔案，用第一個找到的：

1. `<專案資料夾>/Scenecontrol/arcahvdistort.lua`
2. `<專案資料夾>/Scenecontrol/arcahvdistort.js`
3. 同樣兩個檔名，改在程式目錄的 `Scenecontrol/` 裡找

圖片也按同樣順序找：先找專案的 `Scenecontrol/`，再找程式目錄的 `Scenecontrol/`。

開關和重新載入都在「One 功能」面板（`Ctrl+P`）的「通用」分頁：
- 「自定义 scenecontrol」：開啟或關閉腳本功能。
- 「重新加载脚本」：修改腳本後按這個，不用重開譜面。
- 「打开脚本目录」：開啟腳本所在的資料夾。

腳本出錯時，畫面會跳出提示，錯誤也會寫進 Player.log。出錯的腳本會停用，直到重新載入。

## 內建腳本

`install.ps1` 會把下列檔案複製到程式目錄的 `Scenecontrol/`。圖片取自 Arcade-One。

| 類型 | 參數 | 效果 |
|---|---|---|
| `arcahvdistort` | 過渡時間, 開關 | 背景層顯示 Arcahv 的扭曲軌道圖，背景變暗。開關 1 = 顯示，0 = 隱藏 |
| `arcahvdebris` | 過渡時間, 開關 | 前景層顯示緩慢漂浮的碎片 |
| `redline` | 持續時間 | 判定線變紅並閃爍，之後淡出 |
| `bgflash`（JS 範例） | 持續時間, 亮度 | 背景閃白，中心亮起菱形光（`bg_darken.png`） |

範例：

```
scenecontrol(1000,arcahvdistort,500.00,1);
scenecontrol(1000,arcahvdebris,500.00,1);
scenecontrol(2000,bgflash,600.00,1);
scenecontrol(3000,redline,1500.00,0);
scenecontrol(6000,arcahvdistort,800.00,0);
```

這些腳本是依照 Arcade-One 附帶的素材重新寫的近似效果，與 Arcaea 原版不完全相同。可以把它們當作範本修改。

## 腳本格式

```lua
-- OnLoad 可省略：譜面載入後呼叫一次
function OnLoad(events)
  img = CreateSprite("my.png", "background")
end

-- 必須有 OnUpdate：每一幀呼叫，t 是譜面時間（毫秒）
function OnUpdate(t, events)
  img.Alpha = Progress(t, 1000, 500)
end
```

`events` 是此類型所有 scenecontrol 事件的清單，依時間排序。每個事件有三個欄位：
- `Timing`：事件時間。
- `TimingGroup`：時間組編號，0 代表主時間組。
- `Params`：類型名稱之後的參數。數字是數值，其他是字串。

Lua 的陣列從 1 開始，所以第一個參數是 `e.Params[1]`。JavaScript 從 0 開始，是 `e.Params[0]`。

每一幀都會重新執行 `OnUpdate`，所以用 `t` 算出「此時應有的狀態」即可。不要假設上一幀的狀態，因為使用者可能隨意跳轉時間。

## API

### 建立物件

| 函式 | 說明 |
|---|---|
| `CreateSprite(file, layer)` | 圖片。大小預設為圖片原始像素 |
| `CreateText(text, layer)` | 文字，預設 36 號字、置中 |
| `CreateRect(layer)` | 純色矩形，預設 1280x720 白色 |

`layer` 可選以下三種：
- `"background"`：在背景圖之上、軌道之下。
- `"overlay"`：在整個遊玩畫面最前面。
- `"hud"`：與分數、連擊數同一層。

### 物件屬性

| 屬性 | 說明 |
|---|---|
| `X`, `Y` | 位置。原點在畫面中心，向右、向上為正 |
| `Width`, `Height` | 大小 |
| `ScaleX`, `ScaleY` | 縮放 |
| `Rotation` | 角度，逆時針 |
| `Alpha`, `R`, `G`, `B` | 顏色，範圍 0~1 |
| `Visible` | 是否顯示 |
| `Order` | 同一層中的前後順序 |
| `Content`, `Size` | 文字內容與字級，只用於文字物件 |

座標以畫面高 720 為準：`Y` 從 -360 到 360，`X` 的範圍依畫面比例而定，見 `Scene.Width`。

### 全域物件

| 名稱 | 說明 |
|---|---|
| `Track.Alpha`, `Track.R/G/B` | 軌道顏色倍率（主軌道、邊框、分隔線、延伸軌道） |
| `Background.Alpha` | 背景圖透明度 |
| `Score.Alpha`, `Combo.Alpha` | 分數、連擊數透明度 |
| `Scene.Width`, `Scene.Height` | 畫面可見範圍。高固定為 720 |
| `Scene.JudgeLineY` | 判定線的 Y 座標 |
| `Scene.JudgeLineLeft`, `Scene.JudgeLineRight` | 判定線兩端的 X 座標 |
| `Progress(t, start, duration)` | 回傳 `(t - start) / duration`，限制在 0~1 之間 |
| `Ease.Easing(type, from, to, p)` | 緩動函數，與外置工具相同（例如 `"OutQuad"`） |
| `Flat` | 與外置工具相同的輔助函式 |
| `print(...)` | 輸出到 Player.log |

`Track`、`Background`、`Score`、`Combo` 每幀開始前都會重設為 1，所以每幀都要重新設定。多個腳本設定同一個值時，以最後執行的為準。

## 限制

- 內建類型（`trackhide`、`hidegroup`、`enwidenlanes` 等）不會交給腳本，仍由 Arcade-plus 處理。
- 腳本只影響畫面，不會改動譜面或判定。
- 物件在每次載入譜面或重新載入腳本時重建。
- 用「渲染」功能輸出影片時，腳本效果也會錄進去。

# 試玩模式（Playtest）

在原本的「預覽播放」（自動判定）之外，新增可以實際操作、按 Arcaea 規則判定的試玩模式。

## 進入方式

- 點左上角的播放按鈕會跳出對話框，可以選：
  - 預覽播放（自動，原本的播放）
  - 試玩：從目前位置開始
  - 試玩：從頭開始
- 播放熱鍵（Q／Enter）仍然直接進預覽播放，不會跳對話框，平常編輯的流程不變。
- 試玩會從起點前 1.5 秒開始播放。起點之前的物件不計分，分數只用起點之後的物件計算。

## 操作

| 平台 | 輸入 |
|---|---|
| iPad／手機 | 多點觸控 |
| 電腦 | 滑鼠左鍵（一根手指），加上鍵盤 `D F J K` 對應第 1–4 條軌道 |

- 按鍵設定存在 One 偏好的 `PlaytestKeys`，預設 `DFJK`。
- 暫停：按 `Esc`，或點左上角的按鈕。觸控版直接偵測按鈕位置，按到那裡不會被當成打 note。
- 暫停選單有「繼續」「重新開始」「結束試玩」。結束後回到編輯器，音頻時間回到進入試玩前的位置，AUTO 設定也會還原。
- 試玩中只有 `Esc` 有作用，其他熱鍵都停用，因為鍵盤要拿來打 note。編輯操作也會暫停。
- iOS 上介面按鈕要靠 `AdeTouchInput` 把觸控轉成滑鼠。打譜時關掉它，打開暫停選單或結算畫面時再打開，按鈕才按得到（第一版漏了這點，暫停選單點不動）。

## 判定規則

參考的是社群開源播放器 [ArcCreate](https://github.com/Arcthesia/ArcCreate) 重現的 Arcaea 判定。ArcCreate 是 GPL-3.0，Arcade-plus 是 MIT，所以只參考它的規則和數值，程式碼是自己寫的（`Assets/Scripts/Gameplay/Judge/ArcPlaytestJudge.cs`）。

**時間窗**（輸入時間減 note 時間）
- ±25 ms：大 PURE
- ±50 ms：PURE
- ±100 ms：FAR
- 120 ms 內：LOST
- 提早超過 120 ms 按下去，不會碰到任何 note。

**Tap／ArcTap**
- 每次按下只判定一個 note，挑它碰得到的最早那個。同時間的 arctap 和地面 note，優先判 arctap。
- 沒人按的 note，過了 120 ms 判 LOST。
- 判定範圍是世界座標或螢幕座標其中一個命中就算：
  - 地面 note：手指所在的軌道，或判定點附近。
  - ArcTap：左右 3.02（各種寬度的 arctap 會再加寬），往下 3.1、往上 2.5。
  - 碰天空的 note 時，天空線以上的手指一律當作在天空線上。

**Hold**
- 要按一下才會解鎖。可以按的時間是頭之前 120 ms 到尾之後 100 ms。
- 解鎖後，每個判定點有手指在軌道上就是 PURE。超過兩個判定間隔（最多各 250 ms）都沒有手指，就判 LOST。
- 放開之後再按回去不用重新點。
- 沒按住的 hold 會變暗，但一樣卡在判定線上。

**Arc**
- 判定點規則和 hold 相同，判定範圍是左右 1.9、上下 2.5。
- 每種顏色只認一根手指：第一根碰到的手指（最近的那根）就是這個顏色的手指。
- 那根手指在這個顏色還有 arc 經過判定線時放開，這個顏色會鎖住並變紅，時間是判定間隔的 4 倍，最多 1 秒。
- 已經指定手指的顏色被別的手指碰到，會閃紅。
- 不同顏色的 arc 交會時有 600 ms 寬限期，任何手指都算。

**計分**
- 分數 = 10,000,000 × (PURE + FAR/2) ÷ 總物件數 + 大 PURE 數。
- 每個 hold／arc 判定點都算一個物件，判到就算大 PURE。
- 等級：EX+ 9.9M、EX 9.8M、AA 9.5M、A 9.2M、B 8.9M、C 8.6M。
- LOST 會讓 combo 歸零。
- 最後一個物件過後 1.2 秒，或歌曲播完，會顯示結算畫面：分數、等級、PURE（含大 PURE）、FAR、LOST、EARLY／LATE、最大 combo、PURE MEMORY／FULL RECALL。

**判定文字**：沿用 `JudgeDisplay`，所以 FAR／LOST 圖和 EARLY／LATE 現在真的會出現。

**觸控回饋**（照 Arcaea，數值參考 ArcCreate）
- 軌道亮光：手指按在地面軌道上時，該軌道疊上 skin 的 `LaneHit.png`（使用場景原本的 alpha 0.235）；放開後 0.15 秒淡出。手指在判定面上的高度超過 3.25 就不算按在軌道上。鍵盤按鍵也會亮對應的軌道。
- 手指高度線：手指在判定面上的高度達到 2.125 以上時，在那個高度畫一條橫線，最高到天空線（5.5）。這條線複製自 skin 的天空線，透明度降到 55%，每根手指各一條。
- 暫停或結算時清掉所有回饋。

## 程式結構

| 檔案 | 內容 |
|---|---|
| `Gameplay/Judge/ArcPlaytestJudge.cs` | 判定核心（`IJudgeSource` + `IScoreSource`）。每幀吃 `PlaytestPointer` 清單，設定 note 的 Judged／Judging、播特效和音效，透過 `ArcJudgement.Report` 回報 |
| `Compose/OneFeatures/Playtest.cs` | 試玩流程：選擇對話框、輸入收集（EnhancedTouch／滑鼠／鍵盤）、暫停鍵偵測、暫停選單、結算、進出時暫停與還原編輯器 |
| `ArcadeComposeManager.OnPauseClicked` | 先交給 `Playtest.HandlePlayButton()` |
| `ArcScoreManager` | 有 `IScoreSource` 時顯示它的分數和 combo |
| `ArcHoldNoteManager` | 試玩時 hold 一律卡在判定線 |
| `ArcArcRenderer.RedMix` | 鎖住／錯手指時的紅色 arc |
| `AdeInputManager.SuppressHotkeys` | 試玩中只留 Cancel（Esc） |
| `ArcEffectManager.LaneHits` | 原版 Arcade 留下、平常不顯示的 6 個軌道亮光物件，拿來做軌道回饋 |
| `ArcAutoJudge` | 試玩中不再清除判定計數 |

## 還沒做

- 回憶條（recollection gauge）、TRACK LOST。
- 暫停後繼續時的倒數。
- 按鍵設定的介面：目前只能改偏好裡的 `PlaytestKeys`。

## 測過的項目

在電腦測試版（`D:\arcFanmadeProj\arcade-plus-test2`）用自動操作測過：
- 對話框、從頭／從目前位置開始、暫停選單、結束後回到編輯器。
- 按住地面 arc 拿到 PURE。
- 用 `D` 早 81 ms 打 tap，判成 FAR（EARLY）。
- 沒碰到的 note 判 LOST。

觸控還沒在 iPad 上實測。

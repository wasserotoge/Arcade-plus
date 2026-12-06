-- scenecontrol(t, arcahvdistort, 过渡时间, 开关);
-- 开关 1 = 显示 Arcahv 的扭曲轨道背景，0 = 隐藏。过渡时间内淡入/淡出。
-- 例：scenecontrol(20000,arcahvdistort,500.00,1);

local image

-- 每个事件把亮度从当时的值过渡到 0 或 1
local function level(t, events)
  local base, last = 0, nil
  local function at(e, from, time)
    local target = (e.Params[2] or 1) ~= 0 and 1 or 0
    return from + (target - from) * Progress(time, e.Timing, e.Params[1] or 0)
  end
  for _, e in ipairs(events) do
    if e.Timing > t then break end
    if last then base = at(last, base, e.Timing) end
    last = e
  end
  if not last then return 0 end
  return at(last, base, t)
end

function OnLoad(events)
  image = CreateSprite("arcahv-srt.png", "background")
  image.Alpha = 0
end

function OnUpdate(t, events)
  local a = level(t, events)
  image.Visible = a > 0
  if a <= 0 then return end
  -- 铺满宽度，贴在画面下半
  local scale = Scene.Width / 1281
  image.Width = 1281 * scale
  image.Height = 584 * scale
  image.Y = -360 + image.Height / 2
  -- 轻微的横向抖动
  local glitch = math.floor(t / 70) % 13 == 0 and 6 or 0
  image.X = glitch * math.sin(t)
  image.Alpha = a
  Background.Alpha = 1 - 0.6 * a
end

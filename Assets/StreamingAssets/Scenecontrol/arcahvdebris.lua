-- scenecontrol(t, arcahvdebris, 过渡时间, 开关);
-- 开关 1 = 显示飘浮的碎片，0 = 隐藏。碎片会缓慢放大、漂移。
-- 例：scenecontrol(20000,arcahvdebris,1000.00,1);

local image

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
  image = CreateSprite("arcahv-debris.png", "overlay")
  image.Alpha = 0
end

function OnUpdate(t, events)
  local a = level(t, events)
  image.Visible = a > 0
  if a <= 0 then return end
  local scale = Scene.Width / 1279
  -- 8 秒一个循环，慢慢放大并淡出边缘
  local cycle = (t % 8000) / 8000
  local zoom = 1 + 0.08 * cycle
  image.Width = 1279 * scale * zoom
  image.Height = 496 * scale * zoom
  image.Y = 40 + 12 * math.sin(t / 1300)
  image.X = 10 * math.sin(t / 2100)
  image.Alpha = a * (0.85 + 0.15 * math.sin(t / 500))
end

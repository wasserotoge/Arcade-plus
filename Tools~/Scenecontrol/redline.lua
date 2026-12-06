-- scenecontrol(t, redline, 持续时间);
-- 判定线变红闪烁，持续时间结束后淡出。
-- 例：scenecontrol(20000,redline,1000.00,0);

local line

function OnLoad(events)
  line = CreateSprite("redline.png", "overlay")
  line.Alpha = 0
end

function OnUpdate(t, events)
  local a = 0
  for _, e in ipairs(events) do
    if e.Timing > t then break end
    local duration = e.Params[1] or 1000
    local p = Progress(t, e.Timing, duration)
    if p < 1 then
      -- 4 次闪烁，逐渐变弱
      local pulse = 0.5 + 0.5 * math.cos(p * math.pi * 8)
      a = math.max(a, pulse * (1 - p))
    end
  end
  line.Visible = a > 0
  if a <= 0 then return end
  line.X = (Scene.JudgeLineLeft + Scene.JudgeLineRight) / 2
  line.Y = Scene.JudgeLineY
  line.Width = Scene.JudgeLineRight - Scene.JudgeLineLeft
  line.Height = 44
  line.Alpha = a
end

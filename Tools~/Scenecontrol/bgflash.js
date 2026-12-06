// 示例（JavaScript）：scenecontrol(t, bgflash, 持续时间, 亮度);
// 背景闪白并在中心亮起菱形光，持续时间内淡出。亮度 0~1，默认 1。
// 例：scenecontrol(20000,bgflash,600.00,1);

var flash, glow;

function OnLoad(events) {
  flash = CreateRect("background");
  flash.Alpha = 0;
  glow = CreateSprite("bg_darken.png", "background");
  glow.Alpha = 0;
}

function OnUpdate(t, events) {
  var a = 0;
  for (var i = 0; i < events.length; i++) {
    var e = events[i];
    if (e.Timing > t) break;
    var duration = e.Params.length > 0 ? e.Params[0] : 500;
    var strength = e.Params.length > 1 ? e.Params[1] : 1;
    var p = Progress(t, e.Timing, duration);
    if (p < 1) a = Math.max(a, strength * Ease.Easing("OutQuad", 0, 1, 1 - p));
  }
  flash.Visible = glow.Visible = a > 0;
  if (a <= 0) return;
  flash.Width = Scene.Width;
  flash.Height = 720;
  flash.Alpha = a * 0.6;
  glow.Width = glow.Height = 720 * (1 + 0.3 * (1 - a));
  glow.Alpha = a;
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Arcade.Compose.ExternalTools.Api;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime.Interop;
using MoonSharp.Interpreter;
using UnityEngine;

namespace Arcade.Compose.ExternalTools
{
	public enum ToolScriptKind
	{
		Lua,
		JavaScript
	}

	public class ExternalTool
	{
		public string File;
		public ToolScriptKind Kind;
		public string Id;
		public string Name;
		public string[] Params;
		public string[] Defaults;
		// what the user typed last, kept across reloads while the tool exists
		public string[] Values;
	}

	// Loads and runs Arcade-One compatible tool scripts.
	//
	// Lua:  ToolsProviders = {"Id", ...}; ToolsNames = {"Name", ...}; Id_Params = {...}; Id_ParamsValue = {...}
	//       function Id(param1, param2, ...) ... return "message" (or nothing) end
	// JS:   function OnLoad() { return { providers: ["id"], info: { id: { name, params: [...], params_value: { param: default } } } } }
	//       function id(param1, ...) { ...; return "message"; }
	// Every parameter is passed as a string; a returned string is shown to the user.
	public static class ExternalToolScripts
	{
		private const string JsPrelude = "var EventType = { Timing: 0, Tap: 1, Hold: 2, Arc: 3, ArcTap: 4, Camera: 5, SceneControl: 6 };\n"
			+ "var ArcLineType = { B: 0, S: 1, Si: 2, So: 3, SiSi: 4, SiSo: 5, SoSi: 6, SoSo: 7 };\n"
			+ "var console = { log: print };\n";
		private const string Prelude = "EventType = { Timing = 0, Tap = 1, Hold = 2, Arc = 3, ArcTap = 4, Camera = 5, SceneControl = 6 }\n"
			+ "ArcLineType = { B = 0, S = 1, Si = 2, So = 3, SiSi = 4, SiSo = 5, SoSi = 6, SoSo = 7 }\n";

		public static List<ExternalTool> LoadFolder(string folder, List<string> errors)
		{
			var tools = new List<ExternalTool>();
			if (!Directory.Exists(folder)) return tools;
			var files = Directory.GetFiles(folder)
				.Where(f => f.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".js", StringComparison.OrdinalIgnoreCase))
				.OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
			foreach (var file in files)
			{
				try
				{
					tools.AddRange(file.EndsWith(".lua", StringComparison.OrdinalIgnoreCase) ? LoadLua(file) : LoadJs(file));
				}
				catch (Exception ex)
				{
					Debug.LogWarning(ex);
					errors.Add($"{Path.GetFileName(file)}: {Describe(ex)}");
				}
			}
			return tools;
		}

		// Returns the message the tool returned, or null
		public static string Run(ExternalTool tool, string[] args, ToolContext context)
		{
			return tool.Kind == ToolScriptKind.Lua ? RunLua(tool, args, context) : RunJs(tool, args, context);
		}

		public static string Describe(Exception ex)
		{
			for (var e = ex; e != null; e = e.InnerException)
			{
				if (e is ScriptException) return e.Message;
			}
			switch (ex)
			{
				case InterpreterException lua:
					return lua.DecoratedMessage ?? lua.Message;
				case Jint.Runtime.JavaScriptException js:
					return $"{js.Message} (第 {js.Location.Start.Line} 行)";
				case Esprima.ParserException parse:
					return $"语法错误: {parse.Message}";
				case TypeInitializationException tie when tie.InnerException != null:
					return Describe(tie.InnerException);
				case System.Reflection.TargetInvocationException tie when tie.InnerException != null:
					return Describe(tie.InnerException);
			}
			return ex.Message;
		}

		private static string ReadSource(string file)
		{
			return File.ReadAllText(file, Encoding.UTF8);
		}

		// ---- Lua (MoonSharp)

		private static Script CreateLua(ToolContext context)
		{
			UserData.RegistrationPolicy = MoonSharp.Interpreter.Interop.InteropRegistrationPolicy.Automatic;
			var script = new Script(CoreModules.Preset_Default);
			script.Options.DebugPrint = s => Debug.Log($"[外置工具] {s}");
			var g = script.Globals;
			g["Ease"] = UserData.CreateStatic(typeof(Ease));
			g["Flat"] = UserData.CreateStatic(typeof(Flat));
			g["NewArcEvent"] = (Func<int, Api.ArcEvent>)context.NewArcEvent;
			g["AddArcEvent"] = (Action<Api.ArcEvent>)context.AddArcEvent;
			g["RemoveArcEvent"] = (Action<Api.ArcEvent>)context.RemoveArcEvent;
			g["GetSelectedNotes"] = (Func<Table>)(() => ToTable(script, context.GetSelectedNotes()));
			g["GetNotesInRange"] = (Func<int, int, Table>)((a, b) => ToTable(script, context.GetNotesInRange(a, b)));
			g["GetEventsInRange"] = (Func<int, int, Table>)((a, b) => ToTable(script, context.GetEventsInRange(a, b)));
			g["GetCurrentProject"] = (Func<AdeProject>)context.GetCurrentProject;
			g["GetCurrentProjectFolder"] = (Func<string>)context.GetCurrentProjectFolder;
			g["GetSideFromTrack"] = (Func<string, int>)context.GetSideFromTrack;
			script.DoString(Prelude, null, "prelude");
			return script;
		}

		private static Table ToTable(Script script, IEnumerable<Api.ArcEvent> items)
		{
			var table = new Table(script);
			int i = 1;
			foreach (var item in items) table[i++] = item;
			return table;
		}

		private static string[] LuaStrings(Script script, string name, bool required)
		{
			var value = script.Globals.Get(name);
			if (value.Type != DataType.Table)
			{
				if (required) throw new ScriptException($"缺少 {name}");
				return new string[0];
			}
			return value.Table.Values.Select(v => v.Type == DataType.String ? v.String : v.ToPrintString()).ToArray();
		}

		private static IEnumerable<ExternalTool> LoadLua(string file)
		{
			var script = CreateLua(new ToolContext());
			script.DoString(ReadSource(file), null, Path.GetFileName(file));
			var providers = LuaStrings(script, "ToolsProviders", true);
			var names = LuaStrings(script, "ToolsNames", false);
			var tools = new List<ExternalTool>();
			for (int i = 0; i < providers.Length; i++)
			{
				string id = providers[i];
				var parameters = LuaStrings(script, $"{id}_Params", false);
				var defaults = LuaStrings(script, $"{id}_ParamsValue", false);
				tools.Add(new ExternalTool
				{
					File = file,
					Kind = ToolScriptKind.Lua,
					Id = id,
					Name = i < names.Length ? names[i] : id,
					Params = parameters,
					Defaults = Enumerable.Range(0, parameters.Length).Select(k => k < defaults.Length ? defaults[k] : "").ToArray(),
				});
			}
			return tools;
		}

		private static string RunLua(ExternalTool tool, string[] args, ToolContext context)
		{
			var script = CreateLua(context);
			script.DoString(ReadSource(tool.File), null, Path.GetFileName(tool.File));
			var function = script.Globals.Get(tool.Id);
			if (function.Type != DataType.Function) throw new ScriptException($"脚本中没有函数 {tool.Id}");
			var result = script.Call(function, args.Select(a => DynValue.NewString(a ?? "")).ToArray());
			switch (result.Type)
			{
				case DataType.Nil:
				case DataType.Void:
					return null;
				case DataType.String:
					return result.String;
				case DataType.Tuple:
					return result.Tuple.Length > 0 && !result.Tuple[0].IsNil() ? result.Tuple[0].ToPrintString() : null;
				default:
					return result.ToPrintString();
			}
		}

		// ---- JavaScript (Jint)

		private static Engine CreateJs(ToolContext context)
		{
			var engine = new Engine(options =>
			{
				options.TimeoutInterval(TimeSpan.FromSeconds(30));
				options.CatchClrExceptions(ex => ex is ScriptException);
			});
			engine.SetValue("Ease", TypeReference.CreateTypeReference(engine, typeof(Ease)));
			engine.SetValue("Flat", TypeReference.CreateTypeReference(engine, typeof(Flat)));
			engine.SetValue("ArcTap", TypeReference.CreateTypeReference(engine, typeof(Api.ArcTap)));
			engine.SetValue("ArcHold", TypeReference.CreateTypeReference(engine, typeof(Api.ArcHold)));
			engine.SetValue("ArcArc", TypeReference.CreateTypeReference(engine, typeof(Api.ArcArc)));
			engine.SetValue("ArcArcTap", TypeReference.CreateTypeReference(engine, typeof(Api.ArcArcTap)));
			engine.SetValue("ArcTiming", TypeReference.CreateTypeReference(engine, typeof(Api.ArcTiming)));
			engine.SetValue("ArcCamera", TypeReference.CreateTypeReference(engine, typeof(Api.ArcCamera)));
			engine.SetValue("ArcSceneControl", TypeReference.CreateTypeReference(engine, typeof(Api.ArcSceneControl)));
			engine.SetValue("AdeChartDifficulty", TypeReference.CreateTypeReference(engine, typeof(AdeChartDifficulty)));
			engine.SetValue("NewArcEvent", new Func<int, Api.ArcEvent>(context.NewArcEvent));
			engine.SetValue("AddArcEvent", new Action<Api.ArcEvent>(context.AddArcEvent));
			engine.SetValue("RemoveArcEvent", new Action<Api.ArcEvent>(context.RemoveArcEvent));
			engine.SetValue("GetSelectedNotes", new Func<JsValue>(() => ToJsArray(engine, context.GetSelectedNotes())));
			engine.SetValue("GetNotesInRange", new Func<int, int, JsValue>((a, b) => ToJsArray(engine, context.GetNotesInRange(a, b))));
			engine.SetValue("GetEventsInRange", new Func<int, int, JsValue>((a, b) => ToJsArray(engine, context.GetEventsInRange(a, b))));
			engine.SetValue("GetCurrentProject", new Func<AdeProject>(context.GetCurrentProject));
			engine.SetValue("GetCurrentProjectFolder", new Func<string>(context.GetCurrentProjectFolder));
			engine.SetValue("GetSideFromTrack", new Func<string, int>(context.GetSideFromTrack));
			engine.SetValue("print", new Action<object>(s => Debug.Log($"[外置工具] {s}")));
			engine.Execute(JsPrelude);
			return engine;
		}

		private static JsValue ToJsArray(Engine engine, IEnumerable<Api.ArcEvent> items)
		{
			return new JsArray(engine, items.Select(item => JsValue.FromObject(engine, item)).ToArray());
		}

		private static string[] JsStrings(JsValue value)
		{
			if (!(value is JsArray array)) return new string[0];
			var result = new string[array.Length];
			for (uint i = 0; i < array.Length; i++)
			{
				var item = array[i];
				result[i] = item.IsNull() || item.IsUndefined() ? "" : item.ToString();
			}
			return result;
		}

		private static IEnumerable<ExternalTool> LoadJs(string file)
		{
			var engine = CreateJs(new ToolContext());
			engine.Execute(ReadSource(file), Path.GetFileName(file));
			if (!(engine.GetValue("OnLoad") is Jint.Native.Function.Function))
			{
				throw new ScriptException("缺少 OnLoad 函数");
			}
			var loaded = engine.Invoke("OnLoad");
			if (!(loaded is ObjectInstance root)) throw new ScriptException("OnLoad 需要返回对象");
			var providers = JsStrings(root.Get("providers"));
			var info = root.Get("info") as ObjectInstance;
			var tools = new List<ExternalTool>();
			foreach (var id in providers)
			{
				var entry = info?.Get(id) as ObjectInstance;
				var parameters = entry != null ? JsStrings(entry.Get("params")) : new string[0];
				var defaultsObject = entry?.Get("params_value") as ObjectInstance;
				var defaults = parameters.Select(p =>
				{
					var v = defaultsObject?.Get(p);
					return v == null || v.IsNull() || v.IsUndefined() ? "" : v.ToString();
				}).ToArray();
				var name = entry?.Get("name");
				tools.Add(new ExternalTool
				{
					File = file,
					Kind = ToolScriptKind.JavaScript,
					Id = id,
					Name = name == null || name.IsUndefined() || name.IsNull() ? id : name.ToString(),
					Params = parameters,
					Defaults = defaults,
				});
			}
			return tools;
		}

		private static string RunJs(ExternalTool tool, string[] args, ToolContext context)
		{
			var engine = CreateJs(context);
			engine.Execute(ReadSource(tool.File), Path.GetFileName(tool.File));
			if (!(engine.GetValue(tool.Id) is Jint.Native.Function.Function))
			{
				throw new ScriptException($"脚本中没有函数 {tool.Id}");
			}
			var result = engine.Invoke(tool.Id, args.Select(a => (object)(a ?? "")).ToArray());
			if (result.IsUndefined() || result.IsNull()) return null;
			return result.ToString();
		}
	}
}

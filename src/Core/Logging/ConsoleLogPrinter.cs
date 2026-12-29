using System.Diagnostics;
using Godot;

namespace MegaCrit.Sts2.Core.Logging;

public class ConsoleLogPrinter : ILogPrinter
{
	private static string GetLevelTag(LogLevel level)
	{
		return level switch
		{
			LogLevel.VeryDebug => "VERYDEBUG",
			LogLevel.Debug => "DEBUG",
			LogLevel.Load => "LOAD",
			LogLevel.Info => "INFO",
			LogLevel.Warn => "WARN",
			LogLevel.Error => "ERROR",
			_ => "LOG"
		};
	}

	public void Print(LogLevel logLevel, string text, int skipFrames)
	{
		skipFrames++;
		string text2 = GetLevelTag(logLevel);
		switch (logLevel)
		{
		case LogLevel.Error:
		{
			StackTrace value = new StackTrace(skipFrames, fNeedFileInfo: true);
			GD.PrintErr($"[{text2}] {text}\n{value}");
			break;
		}
		case LogLevel.Warn:
			GD.Print("[" + text2 + "] " + text);
			break;
		default:
			GD.Print("[" + text2 + "] " + text);
			break;
		}
	}
}

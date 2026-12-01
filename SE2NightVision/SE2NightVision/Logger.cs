using System;
using System.IO;

namespace SE2NightVision;

internal static class Logger
{
	private static readonly object Lock = new object();

	private static StreamWriter? _writer;

	public static string? LogPath { get; private set; }

	public static void Init()
	{
		try
		{
			string text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "NightVision");
			Directory.CreateDirectory(text);
			LogPath = Path.Combine(text, $"NightVision_{DateTime.Now:yyyyMMdd_HHmmss}_{Environment.ProcessId}.log");
			_writer = new StreamWriter(LogPath, append: false)
			{
				AutoFlush = true
			};
		}
		catch
		{
			_writer = null;
		}
	}

	public static void Write(string message)
	{
		lock (Lock)
		{
			try
			{
				_writer?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {message}");
			}
			catch
			{
			}
		}
	}

	public static void Close()
	{
		lock (Lock)
		{
			try
			{
				_writer?.Dispose();
			}
			catch
			{
			}
			_writer = null;
		}
	}
}

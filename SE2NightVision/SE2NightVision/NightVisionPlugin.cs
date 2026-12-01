using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Keen.VRage.Core;
using Keen.VRage.Core.Input;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Input;
using Keen.VRage.Library.Utils;

namespace SE2NightVision;

public class NightVisionPlugin : IPlugin, IDisposable
{
	private static readonly ConcurrentQueue<string> Messages = new ConcurrentQueue<string>();

	private readonly Timer _timer;

	private bool _hooksInstalled;

	private int _tickQueued;

	private volatile bool _disposed;

	private static int _thermalChainRunning;

	private static bool _inputHooked;

	private static InputId? _toggleKey;

	private static bool _keyWasDown;

	public NightVisionPlugin(PluginHost host)
	{
		Logger.Init();
		Logger.Write("[NightVision] Plugin loaded.");
		_timer = new Timer((object? _) =>
		{
			Pump();
		}, null, TimeSpan.FromSeconds(2L), TimeSpan.FromSeconds(1L));
	}

	public static void Log(string message)
	{
		Messages.Enqueue(message);
	}

	private void Pump()
	{
		try
		{
			if (!_disposed && ManualSingleton<VRageCore>.HasValue)
			{
				if (!_hooksInstalled)
				{
					_hooksInstalled = true;
					try
					{
						Hooks.Install(new Harmony("se2.NightVision".ToLowerInvariant()));
					}
					catch (Exception value)
					{
						Log($"[NightVision] Hook install failed: {value}");
					}
				}
				if (Interlocked.CompareExchange(ref _tickQueued, 1, 0) == 0)
				{
					Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
					{
						Interlocked.Exchange(ref _tickQueued, 0);
						if (_disposed)
						{
							return;
						}
						try
						{
							EngineTick();
						}
						catch (Exception value2)
						{
							Log($"[NightVision] Tick failed: {value2}");
						}
					});
				}
			}
		}
		catch (Exception ex)
		{
			Messages.Enqueue("[NightVision] Pump error: " + ex.Message);
		}
		string result;
		while (Messages.TryDequeue(out result))
		{
			Logger.Write(result);
		}
	}

	private static void EngineTick()
	{
		if (VisionConfig.Poll())
		{
			ResolveToggleKey();
		}
		NightVisionPass.PollSource();
		ThermalPass.PollSource();
		Sessions.Refresh();
		if (!_inputHooked)
		{
			HookInput();
		}
		NightVisionOverlay.Post();
		StartThermalChain();
		HintTick();
	}

	private static void HintTick()
	{
		try
		{
			if (Sessions.Client == null)
			{
				NightVisionHint.OnSessionGone();
			}
			else
			{
				NightVisionHint.Tick();
			}
		}
		catch (Exception value)
		{
			Log($"[NightVision] Hint failed: {value}");
		}
	}

	private static void StartThermalChain()
	{
		if (VisionModes.Mode == VisionMode.Thermal && Interlocked.CompareExchange(ref _thermalChainRunning, 1, 0) == 0)
		{
			Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(ThermalStep);
		}
	}

	private static void ThermalStep()
	{
		try
		{
			if (VisionModes.Mode == VisionMode.Thermal && Sessions.Client == null)
			{
				Sessions.Refresh();
			}
			ThermalHeat.Tick();
		}
		catch (Exception value)
		{
			Log($"[NightVision] Thermal scan failed: {value}");
		}
		if (VisionModes.Mode == VisionMode.Thermal)
		{
			Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(ThermalStep, TimeSpan.FromSeconds(1.0 / (double)Math.Clamp(VisionConfig.Current.ThermalAnimationRate, 1f, 60f)));
		}
		else
		{
			Interlocked.Exchange(ref _thermalChainRunning, 0);
		}
	}

	private static void ResolveToggleKey()
	{
		string toggleKey = VisionConfig.Current.ToggleKey;
		FieldInfo field = typeof(KeyboardInputs).GetField(toggleKey, BindingFlags.IgnoreCase | BindingFlags.Static | BindingFlags.Public);
		if (field?.GetValue(null) is DigitalInput digitalInput)
		{
			_toggleKey = digitalInput.Id;
			NightVisionHint.SetKeyName(field.Name);
			Log("[NightVision] Toggle key: " + field.Name);
		}
		else
		{
			Log("[NightVision] Unknown ToggleKey '" + toggleKey + "' (use a KeyboardInputs name like N, Home, F7) - keeping previous key.");
		}
	}

	private static void HookInput()
	{
		InputDeviceManager instance = Singleton<InputDeviceManager>.Instance;
		if (instance != null)
		{
			instance.OnBeforeProcessInput += OnBeforeProcessInput;
			_inputHooked = true;
			Log("[NightVision] Input hooked.");
		}
	}

	private static void OnBeforeProcessInput(InputDeviceManager dm)
	{
		try
		{
			InputId? toggleKey = _toggleKey;
			if (!toggleKey.HasValue)
			{
				return;
			}
			InputId valueOrDefault = toggleKey.GetValueOrDefault();
			IInputDevice? keyboard = dm.Keyboard;
			int num;
			if (keyboard == null)
			{
				num = 0;
			}
			else
			{
				num = (keyboard.GetDigitalState(valueOrDefault) ? 1 : 0);
				if (num != 0 && !_keyWasDown)
				{
					VisionModes.Cycle();
					StartThermalChain();
					NightVisionOverlay.Post();
					Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(HintTick);
				}
			}
			_keyWasDown = (byte)num != 0;
		}
		catch (Exception ex)
		{
			Log("[NightVision] Input error: " + ex.Message);
		}
	}

	public void Dispose()
	{
		_disposed = true;
		_timer.Dispose();
		string result;
		while (Messages.TryDequeue(out result))
		{
			Logger.Write(result);
		}
		Logger.Close();
	}
}

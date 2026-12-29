using System;
using System.Collections.Generic;
using System.ComponentModel;
using Godot;
using Godot.Bridge;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.Helpers;

namespace MegaCrit.Sts2.Core.Touch;

/// <summary>
/// 触屏输入适配层。Godot 自带的 emulate_mouse_from_touch 已经把单指触摸映射成鼠标左键，
/// 但游戏依赖「右键查看卡牌/遗物详情」和「ESC 返回」，这两类在 iOS 上无处触发。
/// 本类只补这两条，其余手势一律放行给引擎默认行为，避免破坏拖牌手感。
///
/// 手势映射：
///   单指长按 550ms（移动 &lt; 14px）→ 右键按下 + 抬起（打开详情面板，并抑制松手时的模拟左键点击）
///   双指轻点（两指均未明显拖动，600ms 内抬起）→ ui_cancel（关闭面板 / 返回）
///   其余 → 不拦截，交给 emulate_mouse_from_touch
/// </summary>
[ScriptPath("res://src/Core/Touch/TouchInputAdapter.cs")]
public partial class TouchInputAdapter : Node
{
	public new class MethodName : Node.MethodName
	{
		public new static readonly StringName _Ready = "_Ready";

		public new static readonly StringName _ExitTree = "_ExitTree";

		public new static readonly StringName _Input = "_Input";

		public new static readonly StringName _Process = "_Process";

		public new static readonly StringName _Notification = "_Notification";
	}

	public new class PropertyName : Node.PropertyName
	{
	}

	public new class SignalName : Node.SignalName
	{
	}

	private const float LongPressSeconds = 0.42f;
	private const float LongPressMoveTolerance = 16.0f;
	// Two fingers tapping the screen is the only gesture that reaches ui_cancel on iOS, and
	// 0.60s measured from the first finger landing is what thumbs actually need: they land and
	// lift far slower than a key press, and anything tighter made the gesture feel like it had
	// to be aimed. Holding two fingers for a beat and then lifting is what people do, so the
	// window is wide enough to accept that while still being far shorter than the long press
	// that opens the card details.
	private const float TwoFingerTapSeconds = 0.60f;
	private const float TwoFingerMoveTolerance = 24.0f;
	private const double StalePointTimeoutSeconds = 10.0;
	private const ulong LeftReleaseSuppressWindowMs = 1500;

	private static readonly Dictionary<int, TouchPoint> _points = new Dictionary<int, TouchPoint>();

	private static TouchInputAdapter? _instance;
	private static bool _autoloadActive;
	private static bool _longPressFired;
	private static double _firstTouchAt;
	private static int _maxConcurrentTouches;
	private static bool _twoFingerTapCandidate;
	private static bool _twoFingerMoved;
	private static bool _suppressNextLeftRelease;
	private static ulong _suppressLeftReleaseExpiresMs;
	private static ulong _suppressedConsumedFrame = ulong.MaxValue;

	public static bool IsAutoloadActive => _autoloadActive;

	private readonly struct TouchPoint
	{
		public readonly Vector2 StartPosition;
		public readonly Vector2 Position;
		public readonly double StartTime;
		public readonly double LastSeenTime;
		public readonly bool Moved;

		public TouchPoint(Vector2 startPosition, Vector2 position, double startTime, double lastSeenTime, bool moved)
		{
			StartPosition = startPosition;
			Position = position;
			StartTime = startTime;
			LastSeenTime = lastSeenTime;
			Moved = moved;
		}
	}

	public override void _Ready()
	{
		// 触摸事件必须能在 _Input 里看到，即使游戏暂停或界面吞事件。
		ProcessMode = ProcessModeEnum.Always;
		_instance = this;
		_autoloadActive = true;
		ClearAllTouches();
		SetProcess(enable: false);
		try
		{
			MegaCrit.Sts2.Core.Audio.AudioExtensionProbe.RunOnce();
		}
		catch (Exception)
		{
		}
	}

	public override void _ExitTree()
	{
		if (_instance == this)
		{
			_instance = null;
		}
		_autoloadActive = false;
		ClearAllTouches();
		base._ExitTree();
	}

	public override void _Notification(int what)
	{
		HandleNotification(what);
	}

	public override void _Input(InputEvent inputEvent)
	{
		ProcessTouchInput(inputEvent);
	}

	public override void _Process(double delta)
	{
		Tick(GetViewport());
	}

	/// <summary>
	/// 供 NGame 在旧 PCK 未包含本脚本占位符导致 autoload 未挂载时兜底驱动。
	/// 一旦 autoload 自身已就绪（_autoloadActive == true），兜底入口直接跳过，绝不重复触发。
	/// </summary>
	internal static void FallbackProcessInput(InputEvent inputEvent)
	{
		if (!_autoloadActive)
		{
			ProcessTouchInput(inputEvent);
		}
	}

	internal static void FallbackTick(Viewport? viewport)
	{
		if (!_autoloadActive)
		{
			Tick(viewport);
		}
	}

	internal static void FallbackNotification(int what)
	{
		if (!_autoloadActive)
		{
			HandleNotification(what);
		}
	}

	/// <summary>
	/// 当单指长按已经触发合成右键，或双指轻点刚发出 ui_cancel 后，松手瞬间 Godot 的
	/// emulate_mouse_from_touch 仍会补发一次模拟左键抬起。NClickableControl 调用此方法
	/// 消费该抑制标记，避免松手误触发按钮或把刚打开的详情面板又点掉。
	/// </summary>
	internal static bool ConsumeSuppressedLeftRelease()
	{
		ulong currentFrame = Engine.GetProcessFrames();
		if (currentFrame == _suppressedConsumedFrame)
		{
			return true;
		}
		if (!_suppressNextLeftRelease)
		{
			return false;
		}
		_suppressNextLeftRelease = false;
		if (Time.GetTicksMsec() <= _suppressLeftReleaseExpiresMs)
		{
			_suppressedConsumedFrame = currentFrame;
			return true;
		}
		return false;
	}

	internal static void SuppressCurrentLeftRelease()
	{
		ArmLeftReleaseSuppression();
	}

	private static void ArmLeftReleaseSuppression()
	{
		_suppressNextLeftRelease = true;
		_suppressLeftReleaseExpiresMs = Time.GetTicksMsec() + LeftReleaseSuppressWindowMs;
	}

	private static void SetAdapterProcessEnabled(bool enabled)
	{
		if (_instance != null && GodotObject.IsInstanceValid(_instance))
		{
			_instance.SetProcess(enabled);
		}
	}

	private static void HandleNotification(int what)
	{
		// 系统手势（控制中心、通知中心、Home 条上滑或切后台）可能会吞掉触点抬起事件；
		// 失焦或暂停时立即清空状态机，避免幽灵触点永久锁死长按与双指返回。
		if (what == 1005 || what == 2015 || what == 2017)
		{
			ClearAllTouches();
		}
	}

	private static void ClearAllTouches()
	{
		_points.Clear();
		ResetGestureState();
		SetAdapterProcessEnabled(enabled: false);
	}

	private static void ProcessTouchInput(InputEvent inputEvent)
	{
		switch (inputEvent)
		{
			case InputEventScreenTouch touch:
				HandleTouch(touch);
				break;
			case InputEventScreenDrag drag:
				HandleDrag(drag);
				break;
		}
	}

	private static void Tick(Viewport? viewport)
	{
		if (_points.Count == 0)
		{
			return;
		}

		double now = Time.GetTicksMsec() / 1000.0;
		bool hasStale = false;
		foreach (KeyValuePair<int, TouchPoint> pair in _points)
		{
			if (now - pair.Value.LastSeenTime >= StalePointTimeoutSeconds)
			{
				hasStale = true;
				break;
			}
		}
		if (hasStale)
		{
			ClearAllTouches();
			return;
		}

		if (_points.Count != 1 || _longPressFired)
		{
			return;
		}

		foreach (KeyValuePair<int, TouchPoint> pair in _points)
		{
			TouchPoint point = pair.Value;
			if (point.Moved)
			{
				return;
			}
			if (now - point.StartTime < LongPressSeconds)
			{
				return;
			}

			_longPressFired = true;
			ArmLeftReleaseSuppression();
			MobileHaptics.Medium();
			EmitRightClick(viewport, point.Position, pressed: true);
			EmitRightClick(viewport, point.Position, pressed: false);
			return;
		}
	}

	private static void HandleTouch(InputEventScreenTouch touch)
	{
		double now = Time.GetTicksMsec() / 1000.0;

		if (touch.Pressed)
		{
			if (_points.Count == 0)
			{
				_firstTouchAt = now;
				_maxConcurrentTouches = 1;
				_longPressFired = false;
				_twoFingerTapCandidate = false;
				_twoFingerMoved = false;
				_suppressNextLeftRelease = false;
				_points[touch.Index] = new TouchPoint(touch.Position, touch.Position, now, now, moved: false);
				SetAdapterProcessEnabled(enabled: true);
				return;
			}

			bool alreadyTracked = _points.ContainsKey(touch.Index);
			_points[touch.Index] = new TouchPoint(touch.Position, touch.Position, now, now, moved: false);
			if (!alreadyTracked)
			{
				_maxConcurrentTouches = Math.Max(_maxConcurrentTouches, _points.Count);
				// Any multi-finger touch must suppress the emulated primary-finger left release
				// even if finger 0 lifts a few milliseconds before finger 1 completes ui_cancel.
				ArmLeftReleaseSuppression();
				if (_points.Count == 2 && _maxConcurrentTouches == 2)
				{
					_twoFingerTapCandidate = true;
				}
				else if (_points.Count > 2)
				{
					_twoFingerTapCandidate = false;
				}
			}
			return;
		}

		bool hadPoint = _points.Remove(touch.Index);
		if (_points.Count == 0)
		{
			SetAdapterProcessEnabled(enabled: false);
		}

		// 长按已经触发过右键，抬起时不再做别的判断。
		if (_longPressFired)
		{
			if (_points.Count == 0)
			{
				ResetGestureState();
			}
			return;
		}

		if (hadPoint && _points.Count == 0)
		{
			bool twoFingerTap = _twoFingerTapCandidate
				&& !_twoFingerMoved
				&& _maxConcurrentTouches == 2
				&& now - _firstTouchAt <= TwoFingerTapSeconds;

			if (twoFingerTap)
			{
				ArmLeftReleaseSuppression();
				MobileHaptics.Light();
				EmitAction("ui_cancel");
			}

			ResetGestureState();
		}
	}

	private static void HandleDrag(InputEventScreenDrag drag)
	{
		if (!_points.TryGetValue(drag.Index, out TouchPoint point))
		{
			return;
		}

		float dist = point.StartPosition.DistanceTo(drag.Position);
		bool moved = point.Moved || dist > LongPressMoveTolerance;
		if (dist > TwoFingerMoveTolerance)
		{
			_twoFingerMoved = true;
		}

		double now = Time.GetTicksMsec() / 1000.0;
		_points[drag.Index] = new TouchPoint(point.StartPosition, drag.Position, point.StartTime, now, moved);
	}

	private static void ResetGestureState()
	{
		_maxConcurrentTouches = 0;
		_longPressFired = false;
		_twoFingerTapCandidate = false;
		_twoFingerMoved = false;
	}

	private static void EmitRightClick(Viewport? viewport, Vector2 position, bool pressed)
	{
		InputEventMouseButton mouseButton = new InputEventMouseButton
		{
			ButtonIndex = MouseButton.Right,
			Pressed = pressed,
			Position = position,
			GlobalPosition = position,
			ButtonMask = pressed ? MouseButtonMask.Right : 0
		};
		// _Input 收到的 InputEventScreenTouch.Position 已经由 Viewport::_make_input_local
		// 变换到了 canvas 逻辑坐标。若直接丢给 Input.ParseInputEvent，引擎会再乘一次
		// stretch_transform 的逆矩阵，导致右键点击在 iPhone/iPad 上偏移数百像素。
		// 用 Viewport.PushInput(..., inLocalCoords: true) 保持单次变换、精准落点。
		if (viewport != null && GodotObject.IsInstanceValid(viewport))
		{
			viewport.PushInput(mouseButton, inLocalCoords: true);
		}
		else
		{
			Input.ParseInputEvent(mouseButton);
		}
	}

	private static void EmitAction(string action)
	{
		InputEventAction press = new InputEventAction
		{
			Action = action,
			Pressed = true
		};
		Input.ParseInputEvent(press);

		InputEventAction release = new InputEventAction
		{
			Action = action,
			Pressed = false
		};
		Input.ParseInputEvent(release);
	}

	[EditorBrowsable(EditorBrowsableState.Never)]
	internal static List<MethodInfo> GetGodotMethodList()
	{
		List<MethodInfo> list = new List<MethodInfo>(5);
		list.Add(new MethodInfo(MethodName._Ready, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, null, null));
		list.Add(new MethodInfo(MethodName._ExitTree, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, null, null));
		list.Add(new MethodInfo(MethodName._Notification, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, new List<PropertyInfo>
		{
			new PropertyInfo(Variant.Type.Int, "what", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false)
		}, null));
		list.Add(new MethodInfo(MethodName._Input, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, new List<PropertyInfo>
		{
			new PropertyInfo(Variant.Type.Object, "inputEvent", PropertyHint.None, "", PropertyUsageFlags.Default, new StringName("InputEvent"), exported: false)
		}, null));
		list.Add(new MethodInfo(MethodName._Process, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, new List<PropertyInfo>
		{
			new PropertyInfo(Variant.Type.Float, "delta", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false)
		}, null));
		return list;
	}

	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override bool InvokeGodotClassMethod(in godot_string_name method, NativeVariantPtrArgs args, out godot_variant ret)
	{
		if (method == MethodName._Ready && args.Count == 0)
		{
			_Ready();
			ret = default(godot_variant);
			return true;
		}
		if (method == MethodName._ExitTree && args.Count == 0)
		{
			_ExitTree();
			ret = default(godot_variant);
			return true;
		}
		if (method == MethodName._Notification && args.Count == 1)
		{
			_Notification(VariantUtils.ConvertTo<int>(in args[0]));
			ret = default(godot_variant);
			return true;
		}
		if (method == MethodName._Input && args.Count == 1)
		{
			_Input(VariantUtils.ConvertTo<InputEvent>(in args[0]));
			ret = default(godot_variant);
			return true;
		}
		if (method == MethodName._Process && args.Count == 1)
		{
			_Process(VariantUtils.ConvertTo<double>(in args[0]));
			ret = default(godot_variant);
			return true;
		}
		return base.InvokeGodotClassMethod(in method, args, out ret);
	}

	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override bool HasGodotClassMethod(in godot_string_name method)
	{
		if (method == MethodName._Ready)
		{
			return true;
		}
		if (method == MethodName._ExitTree)
		{
			return true;
		}
		if (method == MethodName._Notification)
		{
			return true;
		}
		if (method == MethodName._Input)
		{
			return true;
		}
		if (method == MethodName._Process)
		{
			return true;
		}
		return base.HasGodotClassMethod(in method);
	}

	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override void SaveGodotObjectData(GodotSerializationInfo info)
	{
		base.SaveGodotObjectData(info);
	}

	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override void RestoreGodotObjectData(GodotSerializationInfo info)
	{
		base.RestoreGodotObjectData(info);
	}
}

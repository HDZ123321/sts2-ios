using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Nodes;

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions;

/// <summary>
/// Nudges controls that were authored flush against a screen edge back inside the device safe area.
/// <para>
/// Tracks the offset previously applied to each control so that rotating 180 degrees (Dynamic Island
/// flipping sides) or resizing cleanly restores the authored baseline before clamping into the new
/// <c>NGame.SafeAreaRect</c>, preventing one-way cumulative drift.
/// </para>
/// </summary>
public static class NSafeAreaFit
{
	private static readonly List<Control> _tracked = new List<Control>();
	private static readonly Dictionary<Control, Vector2> _appliedOffsets = new Dictionary<Control, Vector2>();

	public static void Watch(Control control)
	{
		if (!MobileDevice.IsMobile || control == null)
		{
			return;
		}
		if (!_appliedOffsets.ContainsKey(control))
		{
			_tracked.Add(control);
			_appliedOffsets[control] = Vector2.Zero;
		}
		Fit(control);
		Callable.From(() => Fit(control)).CallDeferred();
	}

	public static void FitAll()
	{
		if (_tracked.Count == 0)
		{
			return;
		}
		for (int num = _tracked.Count - 1; num >= 0; num--)
		{
			Control control = _tracked[num];
			if (!GodotObject.IsInstanceValid(control) || !control.IsInsideTree())
			{
				_tracked.RemoveAt(num);
				_appliedOffsets.Remove(control);
			}
			else
			{
				Fit(control);
			}
		}
	}

	/// <summary>
	/// Recomputes and applies the minimal safe-area shift relative to the control's unshifted
	/// baseline. Safe to call repeatedly across orientation flips.
	/// </summary>
	public static void Fit(Control control)
	{
		if (!GodotObject.IsInstanceValid(control) || !control.IsInsideTree())
		{
			return;
		}
		NGame game = NGame.Instance;
		if (game == null || !GodotObject.IsInstanceValid(game))
		{
			return;
		}
		Rect2 safe = game.SafeAreaRect;
		if (safe.Size.X <= 0f || safe.Size.Y <= 0f)
		{
			return;
		}

		// Undo our previous nudge so we always compute the new delta from the authored edge.
		if (_appliedOffsets.TryGetValue(control, out Vector2 prevOffset) && prevOffset != Vector2.Zero)
		{
			control.GlobalPosition -= prevOffset;
		}

		Rect2 rect = control.GetGlobalRect();
		Vector2 delta = Vector2.Zero;
		if (rect.Size.X <= safe.Size.X)
		{
			if (rect.Position.X < safe.Position.X)
			{
				delta.X = safe.Position.X - rect.Position.X;
			}
			else if (rect.End.X > safe.End.X)
			{
				delta.X = safe.End.X - rect.End.X;
			}
		}
		else if (rect.Position.X > safe.Position.X)
		{
			delta.X = safe.Position.X - rect.Position.X;
		}
		if (rect.Size.Y <= safe.Size.Y)
		{
			if (rect.Position.Y < safe.Position.Y)
			{
				delta.Y = safe.Position.Y - rect.Position.Y;
			}
			else if (rect.End.Y > safe.End.Y)
			{
				delta.Y = safe.End.Y - rect.End.Y;
			}
		}
		else if (rect.Position.Y > safe.Position.Y)
		{
			delta.Y = safe.Position.Y - rect.Position.Y;
		}

		if (delta != Vector2.Zero)
		{
			control.GlobalPosition += delta;
		}
		if (_appliedOffsets.ContainsKey(control))
		{
			_appliedOffsets[control] = delta;
		}
	}
}

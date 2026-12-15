using System.Collections.Generic;
using System.ComponentModel;
using Godot;
using Godot.Bridge;
using Godot.NativeInterop;
using MegaCrit.Sts2.Core.ControllerInput;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Localization;

namespace MegaCrit.Sts2.Core.Nodes.Combat;

/// <summary>
/// Node script for the Draw Pile.
/// </summary>
[ScriptPath("res://src/Core/Nodes/Combat/NDrawPileButton.cs")]
public class NDrawPileButton : NCombatCardPile
{
	/// <summary>
	/// Cached StringNames for the methods contained in this class, for fast lookup.
	/// </summary>
	public new class MethodName : NCombatCardPile.MethodName
	{
		/// <summary>
		/// Cached name for the '_Ready' method.
		/// </summary>
		public new static readonly StringName _Ready = "_Ready";

		/// <summary>
		/// Cached name for the '_ExitTree' method.
		/// </summary>
		public new static readonly StringName _ExitTree = "_ExitTree";

		/// <summary>
		/// Cached name for the 'SetAnimInOutPositions' method.
		/// </summary>
		public new static readonly StringName SetAnimInOutPositions = "SetAnimInOutPositions";
	}

	/// <summary>
	/// Cached StringNames for the properties and fields contained in this class, for fast lookup.
	/// </summary>
	public new class PropertyName : NCombatCardPile.PropertyName
	{
		/// <summary>
		/// Cached name for the 'Hotkeys' property.
		/// </summary>
		public new static readonly StringName Hotkeys = "Hotkeys";

		/// <summary>
		/// Cached name for the 'Pile' property.
		/// </summary>
		public new static readonly StringName Pile = "Pile";
	}

	/// <summary>
	/// Cached StringNames for the signals contained in this class, for fast lookup.
	/// </summary>
	public new class SignalName : NCombatCardPile.SignalName
	{
	}

	protected override string[] Hotkeys => new string[1] { MegaInput.viewDrawPile };

	protected override PileType Pile => PileType.Draw;

	/// <summary>
	/// The scene-authored position of the button, captured before any tween moves it. The safe area
	/// inset is applied on top of this rather than on top of the live position, otherwise every
	/// window resize would stack another copy of the inset.
	/// </summary>
	private Vector2 _scenePosition;

	private bool _scenePositionCaptured;

	private Window? _sizeChangedWindow;

	public override void _Ready()
	{
		ConnectSignals();
		_emptyPileMessage = new LocString("combat_messages", "OPEN_EMPTY_DRAW");
		_sizeChangedWindow = GetTree().Root;
		_sizeChangedWindow.Connect(Viewport.SignalName.SizeChanged, new Callable(this, MethodName.SetAnimInOutPositions));
		SetAnimInOutPositions();
	}

	public override void _ExitTree()
	{
		if (_sizeChangedWindow != null && GodotObject.IsInstanceValid(_sizeChangedWindow))
		{
			Callable callable = new Callable(this, MethodName.SetAnimInOutPositions);
			if (_sizeChangedWindow.IsConnected(Viewport.SignalName.SizeChanged, callable))
			{
				_sizeChangedWindow.Disconnect(Viewport.SignalName.SizeChanged, callable);
			}
		}
		_sizeChangedWindow = null;
		base._ExitTree();
	}

	/// <summary>
	/// Anchors the pile button to the bottom-left corner of the safe area so the home indicator and
	/// the rounded corners do not sit on top of it. The scene places it with fixed offsets, which on a
	/// phone leaves it inside the gesture strip.
	/// </summary>
	protected override void SetAnimInOutPositions()
	{
		if (!_scenePositionCaptured)
		{
			_scenePosition = base.Position;
			_scenePositionCaptured = true;
		}
		Vector2 prevShowPos = _showPosition;
		Vector2 corner = _scenePosition;
		NGame game = NGame.Instance;
		if (game != null)
		{
			// Bottom-left corner: shift right by left inset (+X) and up by bottom inset (-Y).
			// Summing TopLeft + BottomRight cancelled X to 0 on symmetric iPhones and pushed the
			// button off-screen on asymmetric notches.
			corner += new Vector2(game.SafeAreaInsetTopLeft.X, game.SafeAreaInsetBottomRight.Y);
		}
		_showPosition = corner;
		_hidePosition = corner + new Vector2(-150f, 100f);
		if (IsInsideTree() && !IsPositionTweenRunning && (base.Position == prevShowPos || base.Position == _scenePosition))
		{
			base.Position = _showPosition;
		}
	}

	/// <summary>
	/// Get the method information for all the methods declared in this class.
	/// This method is used by Godot to register the available methods in the editor.
	/// Do not call this method.
	/// </summary>
	[EditorBrowsable(EditorBrowsableState.Never)]
	internal new static List<MethodInfo> GetGodotMethodList()
	{
		List<MethodInfo> list = new List<MethodInfo>(3);
		list.Add(new MethodInfo(MethodName._Ready, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, null, null));
		list.Add(new MethodInfo(MethodName._ExitTree, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, null, null));
		list.Add(new MethodInfo(MethodName.SetAnimInOutPositions, new PropertyInfo(Variant.Type.Nil, "", PropertyHint.None, "", PropertyUsageFlags.Default, exported: false), MethodFlags.Normal, null, null));
		return list;
	}

	/// <inheritdoc />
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
		if (method == MethodName.SetAnimInOutPositions && args.Count == 0)
		{
			SetAnimInOutPositions();
			ret = default(godot_variant);
			return true;
		}
		return base.InvokeGodotClassMethod(in method, args, out ret);
	}

	/// <inheritdoc />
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
		if (method == MethodName.SetAnimInOutPositions)
		{
			return true;
		}
		return base.HasGodotClassMethod(in method);
	}

	/// <inheritdoc />
	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override bool GetGodotClassPropertyValue(in godot_string_name name, out godot_variant value)
	{
		if (name == PropertyName.Hotkeys)
		{
			value = VariantUtils.CreateFrom<string[]>(Hotkeys);
			return true;
		}
		if (name == PropertyName.Pile)
		{
			value = VariantUtils.CreateFrom<PileType>(Pile);
			return true;
		}
		return base.GetGodotClassPropertyValue(in name, out value);
	}

	/// <summary>
	/// Get the property information for all the properties declared in this class.
	/// This method is used by Godot to register the available properties in the editor.
	/// Do not call this method.
	/// </summary>
	[EditorBrowsable(EditorBrowsableState.Never)]
	internal new static List<PropertyInfo> GetGodotPropertyList()
	{
		List<PropertyInfo> list = new List<PropertyInfo>();
		list.Add(new PropertyInfo(Variant.Type.PackedStringArray, PropertyName.Hotkeys, PropertyHint.None, "", PropertyUsageFlags.ScriptVariable, exported: false));
		list.Add(new PropertyInfo(Variant.Type.Int, PropertyName.Pile, PropertyHint.None, "", PropertyUsageFlags.ScriptVariable, exported: false));
		return list;
	}

	/// <inheritdoc />
	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override void SaveGodotObjectData(GodotSerializationInfo info)
	{
		base.SaveGodotObjectData(info);
	}

	/// <inheritdoc />
	[EditorBrowsable(EditorBrowsableState.Never)]
	protected override void RestoreGodotObjectData(GodotSerializationInfo info)
	{
		base.RestoreGodotObjectData(info);
	}
}

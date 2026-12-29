using System;
using System.Runtime.InteropServices;
using MegaCrit.Sts2.Core.Saves;

namespace MegaCrit.Sts2.Core.Helpers;

/// <summary>
/// Zero-overhead native iOS Taptic Engine bridge. Resolves <c>sts2_ios_haptic</c> from the main
/// executable image at runtime so desktop builds and headless tests pay nothing and have no link
/// dependency, while avoiding Godot 4.5.1's <c>Input.VibrateHandheld</c> unconditional <c>NSLog</c>.
/// </summary>
public static unsafe class MobileHaptics
{
	private static bool _probed;

	private static delegate* unmanaged[Cdecl]<int, void> _nativeHaptic;

	private static bool IsEnabled
	{
		get
		{
			if (!MobileDevice.IsMobile)
			{
				return false;
			}
			try
			{
				PrefsSave? prefs = SaveManager.Instance?.PrefsSave;
				if (prefs != null && prefs.ScreenShakeOptionIndex == 0)
				{
					return false;
				}
			}
			catch (Exception)
			{
			}
			return true;
		}
	}

	/// <summary>Subtle wheel-detent tick when scrubbing across cards or hovering targets.</summary>
	public static void Selection()
	{
		Trigger(0);
	}

	/// <summary>Crisp light tap when crossing the play threshold or confirming secondary actions.</summary>
	public static void Light()
	{
		Trigger(1);
	}

	/// <summary>Medium confirmation pulse when long-press inspection triggers.</summary>
	public static void Medium()
	{
		Trigger(2);
	}

	/// <summary>Firm tactile click for turn-end or decisive state transitions.</summary>
	public static void Rigid()
	{
		Trigger(3);
	}

	private static void Trigger(int kind)
	{
		if (!IsEnabled)
		{
			return;
		}
		if (!_probed)
		{
			_probed = true;
			try
			{
				IntPtr mainHandle = NativeLibrary.GetMainProgramHandle();
				if (mainHandle != IntPtr.Zero && NativeLibrary.TryGetExport(mainHandle, "sts2_ios_haptic", out IntPtr symbol) && symbol != IntPtr.Zero)
				{
					_nativeHaptic = (delegate* unmanaged[Cdecl]<int, void>)symbol;
				}
			}
			catch (Exception)
			{
				_nativeHaptic = null;
			}
		}
		if (_nativeHaptic != null)
		{
			_nativeHaptic(kind);
		}
	}
}

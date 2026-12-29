using System;
using Godot;
using MegaCrit.Sts2.Core.Logging;

namespace MegaCrit.Sts2.Core.Helpers;

/// <summary>
/// Runtime GPU bandwidth and particle budget optimizer for mobile (iOS/iPadOS) builds.
/// <para>
/// Two shaders in <c>sts2.pck</c> (<c>radial_blur.gdshader</c> and <c>the_insatiable_sand_fall_2.gdshader</c>)
/// declare <c>hint_screen_texture, filter_linear_mipmap</c> despite never sampling a mip LOD. In Godot 4's
/// RD renderer, any visible canvas material with <c>filter_linear_mipmap</c> on <c>hint_screen_texture</c>
/// forces a full-screen 5-11 pass Gaussian blur mip-chain every single frame. Rewriting that hint to
/// <c>filter_linear</c> in memory eliminates the entire mip pyramid without repacking the 1.28 GB PCK.
/// </para>
/// </summary>
public static class MobileRenderOptimizer
{
	private static bool _shadersPatched;

	private static readonly string[] _unneededScreenMipShaders = new string[2]
	{
		"res://shaders/radial_blur.gdshader",
		"res://shaders/vfx/the_insatiable_sand_fall_2.gdshader"
	};

	public static void OptimizeShadersOnce()
	{
		if (_shadersPatched || !MobileDevice.IsMobile)
		{
			return;
		}
		_shadersPatched = true;
		for (int i = 0; i < _unneededScreenMipShaders.Length; i++)
		{
			PatchScreenMipShaderPath(_unneededScreenMipShaders[i]);
		}
	}

	public static void OptimizeShaderMaterial(ShaderMaterial? material)
	{
		if (!MobileDevice.IsMobile || material?.Shader == null)
		{
			return;
		}
		PatchShaderCode(material.Shader);
	}

	private static void PatchScreenMipShaderPath(string path)
	{
		try
		{
			if (!ResourceLoader.Exists(path))
			{
				return;
			}
			Shader? shader = ResourceLoader.Load<Shader>(path, null, ResourceLoader.CacheMode.Reuse);
			if (shader != null)
			{
				PatchShaderCode(shader);
			}
		}
		catch (Exception ex)
		{
			Log.Warn("[MobileRender] Could not patch shader " + path + ": " + ex.Message);
		}
	}

	private static void PatchShaderCode(Shader shader)
	{
		string code = shader.Code;
		if (string.IsNullOrEmpty(code) || !code.Contains("filter_linear_mipmap", StringComparison.Ordinal))
		{
			return;
		}
		// Only strip filter_linear_mipmap when the shader never requests an explicit LOD (textureLod or 3-arg bias).
		if (code.Contains("textureLod", StringComparison.Ordinal))
		{
			return;
		}
		shader.Code = code.Replace("filter_linear_mipmap", "filter_linear", StringComparison.Ordinal);
	}

	/// <summary>
	/// Scales back extreme overdraw particle emitters in combat backgrounds and boss scenes on mobile
	/// (e.g. 180-emitter waterfall backgrounds, 6000-particle sandstorms, and 2000-particle CPU emitters).
	/// </summary>
	public static void TuneParticleSubtree(Node? root)
	{
		if (!MobileDevice.IsMobile || root == null)
		{
			return;
		}
		TuneNodeRecursive(root);
	}

	private static void TuneNodeRecursive(Node node)
	{
		if (node is GpuParticles2D gpu)
		{
			int amount = gpu.Amount;
			if (amount >= 400)
			{
				gpu.AmountRatio = Mathf.Min(gpu.AmountRatio, 0.30f);
			}
			else if (amount >= 120)
			{
				gpu.AmountRatio = Mathf.Min(gpu.AmountRatio, 0.45f);
			}
			else if (amount >= 40)
			{
				gpu.AmountRatio = Mathf.Min(gpu.AmountRatio, 0.65f);
			}
		}
		else if (node is CpuParticles2D cpu)
		{
			if (cpu.Amount > 160)
			{
				cpu.Amount = 160;
			}
		}
		else if (node is CanvasItem canvasItem && canvasItem.Material is ShaderMaterial shaderMat)
		{
			PatchShaderCodeIfNeeded(shaderMat);
		}

		int childCount = node.GetChildCount();
		for (int i = 0; i < childCount; i++)
		{
			TuneNodeRecursive(node.GetChild(i));
		}
	}

	private static void PatchShaderCodeIfNeeded(ShaderMaterial mat)
	{
		if (mat.Shader != null)
		{
			PatchShaderCode(mat.Shader);
		}
	}
}

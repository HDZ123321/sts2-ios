using System;
using MegaCrit.Sts2.Core.TestSupport;

namespace Watcher.Code.Compatibility;

/// <summary>
/// Legacy test-only compatibility wrapper. In v0.113.1 <c>CardSelectCmd.UseSelector</c> moved to
/// <c>CardSelectorStack.UseSelector(Player, ICardSelector)</c>; kept as a reflection-free no-op
/// disposable so NativeAOT trimming never trips on removed methods.
/// </summary>
public static class CardSelectCmdCompatibility
{
	private sealed class NoOpDisposable : IDisposable
	{
		public static readonly NoOpDisposable Instance = new NoOpDisposable();

		public void Dispose()
		{
		}
	}

	public static IDisposable UseSelector(ICardSelector selector, bool localOnly = false)
	{
		return NoOpDisposable.Instance;
	}
}

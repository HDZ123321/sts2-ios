using Godot;
using MegaCrit.Sts2.Core.Touch;

namespace MegaCrit.Sts2.Core.Nodes.GodotExtensions;

/// <summary>
/// Shared zero-allocation kinetic scrolling state for touch/mouse scroll surfaces
/// (<c>NScrollableContainer</c>, <c>NCardGrid</c>, <c>NMapScreen</c>, <c>NRewardsScreen</c>).
/// Tracks native <see cref="T:Godot.InputEventScreenDrag" /> velocity when available, falls back
/// to time-normalized mouse deltas, decays exponentially with iOS-like friction, and suppresses
/// accidental child button clicks when a tap catches a fast-gliding list mid-flight.
/// </summary>
internal struct TouchScrollInertia
{
	private const float FlingFriction = 3.6f;

	private const float MinFlingVelocity = 120f;

	private const float MaxFlingVelocity = 6000f;

	private const float CatchStopSuppressVelocity = 180f;

	private const ulong DragSampleMaxAgeMsec = 100uL;

	private float _velocityY;

	private ulong _lastSampleMsec;

	private bool _hasScreenDragVelocity;

	private float _pendingMouseDeltaY;

	public float VelocityY => _velocityY;

	public bool IsGliding => Mathf.Abs(_velocityY) >= MinFlingVelocity * 0.25f;

	public void OnPress()
	{
		if (Mathf.Abs(_velocityY) >= CatchStopSuppressVelocity)
		{
			TouchInputAdapter.SuppressCurrentLeftRelease();
		}
		Stop();
	}

	public void Stop()
	{
		_velocityY = 0f;
		_lastSampleMsec = 0uL;
		_hasScreenDragVelocity = false;
		_pendingMouseDeltaY = 0f;
	}

	public void TrackScreenDrag(float screenVelocityY, Viewport? viewport)
	{
		float scaleY = 1f;
		if (viewport != null)
		{
			Vector2 visibleSize = viewport.GetVisibleRect().Size;
			Vector2I windowSize = DisplayServer.WindowGetSize();
			if (visibleSize.Y > 0f && windowSize.Y > 0)
			{
				scaleY = (float)windowSize.Y / visibleSize.Y;
			}
		}
		float canvasVelocityY = Mathf.Clamp(screenVelocityY / scaleY, 0f - MaxFlingVelocity, MaxFlingVelocity);
		ulong now = Time.GetTicksMsec();
		if (!_hasScreenDragVelocity || _lastSampleMsec == 0uL || now - _lastSampleMsec > DragSampleMaxAgeMsec)
		{
			_velocityY = canvasVelocityY;
		}
		else
		{
			_velocityY = Mathf.Lerp(_velocityY, canvasVelocityY, 0.35f);
		}
		_lastSampleMsec = now;
		_hasScreenDragVelocity = true;
	}

	public void TrackMouseDelta(float deltaY)
	{
		if (_hasScreenDragVelocity)
		{
			return;
		}
		ulong now = Time.GetTicksMsec();
		if (_lastSampleMsec == 0uL || now - _lastSampleMsec > DragSampleMaxAgeMsec)
		{
			_lastSampleMsec = now;
			_pendingMouseDeltaY = 0f;
			return;
		}
		_pendingMouseDeltaY += deltaY;
		ulong elapsed = now - _lastSampleMsec;
		if (elapsed < 4uL)
		{
			return;
		}
		_lastSampleMsec = now;
		float instantVelocity = Mathf.Clamp(_pendingMouseDeltaY * 1000f / (float)elapsed, 0f - MaxFlingVelocity, MaxFlingVelocity);
		_pendingMouseDeltaY = 0f;
		_velocityY = Mathf.Lerp(_velocityY, instantVelocity, 0.35f);
	}

	public void BeginFling()
	{
		ulong now = Time.GetTicksMsec();
		if (_lastSampleMsec == 0uL || now - _lastSampleMsec > DragSampleMaxAgeMsec * 2uL || Mathf.Abs(_velocityY) < MinFlingVelocity)
		{
			_velocityY = 0f;
			return;
		}
		_velocityY = Mathf.Clamp(_velocityY, 0f - MaxFlingVelocity, MaxFlingVelocity);
	}

	public void Advance(double delta, bool isDragging, bool isScrollbarPressed, float limitA, float limitB, ref float targetPosY)
	{
		if (isDragging || isScrollbarPressed || _velocityY == 0f)
		{
			return;
		}
		float dt = (float)delta;
		targetPosY += _velocityY * dt;
		_velocityY *= Mathf.Exp(0f - FlingFriction * dt);
		if (Mathf.Abs(_velocityY) < MinFlingVelocity * 0.25f)
		{
			_velocityY = 0f;
			return;
		}
		float min = Mathf.Min(limitA, limitB);
		float max = Mathf.Max(limitA, limitB);
		if (targetPosY <= min || targetPosY >= max)
		{
			targetPosY = Mathf.Clamp(targetPosY, min, max);
			_velocityY = 0f;
		}
	}
}

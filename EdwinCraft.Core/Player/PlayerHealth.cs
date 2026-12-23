using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Player;

/// <summary>What hurt a player.</summary>
public enum DamageCause { Other, Fall, Drowning, Burning, Hit }

/// <summary>
/// Survival basics for a walking player: health, fall damage, drowning, burning blocks (lava) and slow regeneration.
/// Flying is free of damage. Health is in half hearts (20 = ten hearts). Pure logic, driven once per walking step.
/// </summary>
public sealed class PlayerHealth
{
    public const float Max = 20;
    /// <summary>Falls up to this many blocks are free; every further full block costs one half heart.</summary>
    public const float SafeFallBlocks = 3;
    /// <summary>Seconds of air under water before drowning starts.</summary>
    public const float MaxAir = 10;
    /// <summary>Air comes back this many times faster than it runs out.</summary>
    public const float AirRefillRate = 5;
    /// <summary>Drowning damage (half hearts) every <see cref="DrowningInterval"/> seconds once the air is gone.</summary>
    public const float DrowningDamage = 2;
    public const float DrowningInterval = 1;
    /// <summary>Regeneration starts this long after the last damage and then heals one half heart per <see cref="RegenInterval"/>.</summary>
    public const float RegenDelay = 5;
    public const float RegenInterval = 3;
    /// <summary>Touching a damaging block (lava) hurts at once and then every this many seconds.</summary>
    public const float ContactInterval = 0.5f;

    /// <summary>Changes all damage, and whether wounds heal by themselves.</summary>
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;

    public float Health { get; private set; } = Max;
    public float Air { get; private set; } = MaxAir;
    public bool IsDead => Health <= 0;

    /// <summary>Seconds since the last damage; drives regeneration and the red damage flash.</summary>
    public float SinceDamage { get; private set; } = float.PositiveInfinity;

    /// <summary>What the last damage came from; for the dead what they died of.</summary>
    public DamageCause LastCause { get; private set; }

    /// <summary>Raised with the health lost (half hearts) whenever health drops.</summary>
    public event Action<float>? Damaged;

    private float? _fallStartY;
    private bool _wasOnGround = true;
    private float _drownClock, _regenClock;
    private float _contactClock = ContactInterval;

    /// <summary>
    /// Advances one walking step. <paramref name="feetY"/> is the body's feet height after the step,
    /// <paramref name="bodyInFluid"/> whether the lower body is in water (cancels the fall) and
    /// <paramref name="eyesInFluid"/> whether the head is under water (uses up air) and
    /// <paramref name="contactDamage"/> the half hearts per second the blocks the body touches cost (0 for none).
    /// </summary>
    public void Update(float seconds, float feetY, bool onGround, bool bodyInFluid, bool eyesInFluid, float contactDamage = 0)
    {
        if (seconds <= 0 || IsDead) return;
        SinceDamage += seconds;

        // Fall damage: remember the highest point since leaving the ground; water breaks the fall.
        if (bodyInFluid)
        {
            _fallStartY = null;
        }
        else if (!onGround)
        {
            _fallStartY = _fallStartY is { } start ? MathF.Max(start, feetY) : feetY;
        }
        else if (!_wasOnGround || _fallStartY != null)
        {
            if (_fallStartY is { } start)
            {
                float blocks = start - feetY;
                float damage = MathF.Floor(blocks - SafeFallBlocks);
                if (damage > 0) TakeDamage(damage, DamageCause.Fall);
            }
            _fallStartY = null;
        }
        _wasOnGround = onGround;

        // Drowning.
        if (eyesInFluid)
        {
            Air = MathF.Max(0, Air - seconds);
            if (Air <= 0)
            {
                _drownClock += seconds;
                while (_drownClock >= DrowningInterval && !IsDead)
                {
                    _drownClock -= DrowningInterval;
                    TakeDamage(DrowningDamage, DamageCause.Drowning);
                }
            }
        }
        else
        {
            Air = MathF.Min(MaxAir, Air + seconds * AirRefillRate);
            _drownClock = 0;
        }

        // Burning blocks: damage at first touch, then every ContactInterval.
        if (contactDamage > 0)
        {
            _contactClock += seconds;
            while (_contactClock >= ContactInterval && !IsDead)
            {
                _contactClock -= ContactInterval;
                TakeDamage(contactDamage * ContactInterval, DamageCause.Burning);
            }
        }
        else _contactClock = ContactInterval;

        // Regeneration.
        if (Health < Max && SinceDamage >= RegenDelay && !IsDead && Difficulty != Difficulty.Hard)
        {
            _regenClock += seconds;
            while (_regenClock >= RegenInterval && Health < Max)
            {
                _regenClock -= RegenInterval;
                Health = MathF.Min(Max, Health + 1);
            }
        }
        else _regenClock = 0;
    }

    /// <summary>Lowers health by <paramref name="amount"/> half hearts (never below 0), more or less by <see cref="Difficulty"/>.</summary>
    public void TakeDamage(float amount, DamageCause cause = DamageCause.Other)
    {
        amount *= Difficulty switch { Difficulty.Peaceful => 0, Difficulty.Easy => 0.5f, Difficulty.Hard => 1.5f, _ => 1 };
        if (amount <= 0 || IsDead) return;
        float lost = MathF.Min(amount, Health);
        Health -= lost;
        LastCause = cause;
        SinceDamage = 0;
        _regenClock = 0;
        Damaged?.Invoke(lost);
    }

    /// <summary>Gives back <paramref name="amount"/> half hearts (food); the dead stay dead.</summary>
    public void Heal(float amount)
    {
        if (amount > 0 && !IsDead) Health = MathF.Min(Max, Health + amount);
    }

    /// <summary>Forgets the current fall, e.g. after a teleport or switching from flight to walking.</summary>
    public void ResetFall()
    {
        _fallStartY = null;
        _wasOnGround = true;
    }

    /// <summary>Full health and air, as after a respawn.</summary>
    public void Reset()
    {
        Health = Max;
        Air = MaxAir;
        SinceDamage = float.PositiveInfinity;
        _drownClock = _regenClock = 0;
        _contactClock = ContactInterval;
        ResetFall();
    }

    /// <summary>Restores saved health; out-of-range or non-finite values give full health, and a saved 0 is not kept dead.</summary>
    public void Restore(float? health)
    {
        Reset();
        if (health is { } h && float.IsFinite(h) && h > 0) Health = MathF.Min(Max, h);
    }
}

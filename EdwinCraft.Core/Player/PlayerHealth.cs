using EdwinCraft.Core.Settings;

namespace EdwinCraft.Core.Player;

/// <summary>What hurt a player.</summary>
public enum DamageCause { Other, Fall, Drowning, Burning, Hit }

/// <summary>
/// Survival basics for a walking player: health, fall damage, drowning, burning blocks (lava), slow regeneration and, if switched on, hunger.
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
    /// <summary>Seconds in which a walking player gets one half food point hungrier.</summary>
    public const float HungerInterval = 40;
    /// <summary>Food (half points) each half heart of regeneration uses up.</summary>
    public const float RegenFood = 0.5f;
    /// <summary>With this much food or less, health no longer comes back by itself.</summary>
    public const float HungryBelow = 6;
    /// <summary>Without any food one half heart is lost this often, but never below <see cref="StarvedHealth"/>.</summary>
    public const float StarvingInterval = 5;
    public const float StarvedHealth = 4;

    /// <summary>Changes all damage, and whether wounds heal by themselves.</summary>
    public Difficulty Difficulty { get; set; } = Difficulty.Normal;

    public float Health { get; private set; } = Max;
    public float Air { get; private set; } = MaxAir;
    public bool IsDead => Health <= 0;

    /// <summary>Whether the player gets hungry. Off: food heals directly and <see cref="Food"/> stays as it is.</summary>
    public bool Hunger { get; set; }
    /// <summary>How well fed the player is, in half points like the hearts (20 = full).</summary>
    public float Food { get; private set; } = Max;
    /// <summary>Whether eating does any good now.</summary>
    public bool CanEat => !IsDead && (Hunger ? Food <= Max - 1 : Health < Max);

    /// <summary>Seconds since the last damage; drives regeneration and the red damage flash.</summary>
    public float SinceDamage { get; private set; } = float.PositiveInfinity;

    /// <summary>What the last damage came from; for the dead what they died of.</summary>
    public DamageCause LastCause { get; private set; }

    /// <summary>Raised with the health lost (half hearts) whenever health drops.</summary>
    public event Action<float>? Damaged;

    private float? _fallStartY;
    private bool _wasOnGround = true;
    private float _drownClock, _regenClock, _starveClock;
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

        if (Hunger) GetHungry(seconds);

        // Regeneration. With hunger it costs food, which is the only way food heals, so it is there on hard, too.
        if (Health < Max && (Hunger ? Food > HungryBelow : Difficulty != Difficulty.Hard) && SinceDamage >= RegenDelay && !IsDead)
        {
            _regenClock += seconds;
            while (_regenClock >= RegenInterval && Health < Max)
            {
                _regenClock -= RegenInterval;
                Health = MathF.Min(Max, Health + 1);
                if (Hunger) Food = MathF.Max(0, Food - RegenFood);
            }
        }
        else _regenClock = 0;
    }

    private void GetHungry(float seconds)
    {
        if (IsDead) return;
        Food = MathF.Max(0, Food - seconds / HungerInterval);
        if (Food > 0 || Health <= StarvedHealth)
        {
            _starveClock = 0;
            return;
        }
        _starveClock += seconds;
        while (_starveClock >= StarvingInterval && Health > StarvedHealth)
        {
            _starveClock -= StarvingInterval;
            TakeDamage(MathF.Min(1, Health - StarvedHealth));
        }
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

    /// <summary>Eats something worth <paramref name="amount"/>: it fills the player up, or heals at once while hunger is off.</summary>
    public void Eat(float amount)
    {
        if (!Hunger) Heal(amount);
        else if (amount > 0 && !IsDead) Food = MathF.Min(Max, Food + amount);
    }

    /// <summary>Gives back <paramref name="amount"/> half hearts; the dead stay dead.</summary>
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

    /// <summary>Full health, food and air, as after a respawn.</summary>
    public void Reset()
    {
        Health = Max;
        Food = Max;
        Air = MaxAir;
        SinceDamage = float.PositiveInfinity;
        _drownClock = _regenClock = _starveClock = 0;
        _contactClock = ContactInterval;
        ResetFall();
    }

    /// <summary>Restores saved health and food; out-of-range or non-finite values give full ones, and a saved health of 0 is not kept dead.</summary>
    public void Restore(float? health, float? food = null)
    {
        Reset();
        if (health is { } h && float.IsFinite(h) && h > 0) Health = MathF.Min(Max, h);
        if (food is { } f && float.IsFinite(f) && f >= 0) Food = MathF.Min(Max, f);
    }
}

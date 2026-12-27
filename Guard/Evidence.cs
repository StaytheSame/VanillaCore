using System;
using System.Collections.Generic;

namespace VanillaCore;

internal sealed class Evidence
{
    readonly Queue<float> times = new();
    float last = float.NegativeInfinity;
    public int Record(float now, int window, int cooldown)
    {
        if (now - last < cooldown) return 0;
        while (times.Count > 0 && now - times.Peek() >= window) times.Dequeue();
        times.Enqueue(now);
        last = now;
        return times.Count;
    }
}

internal sealed class Burst
{
    float previous;
    int shots;
    public bool Shot(float now, bool sameAim, int required)
    {
        if (!sameAim || now - previous > .24f || now <= previous) shots = 0;
        previous = now;
        if (++shots < required) return false;
        shots = 0;
        return true;
    }
    public void Reset() => shots = 0;
}

internal sealed class Flight
{
    float previous, start, lastY;
    bool tracking;
    public void Reset() => tracking = false;
    public bool Sample(float now, float y, int seconds)
    {
        float dt = now - previous;
        if (!tracking || dt > .95f || dt <= 0 || y - lastY < -2f * dt)
            start = now;
        previous = now;
        tracking = true;
        lastY = y;
        if (now - start < seconds) return false;
        start = now;
        return true;
    }
}

internal static class Aim
{
    public static bool Suspicious(float distance, float angle, float threshold, float spreadDegrees)
        => distance >= 20f && angle > threshold + Math.Max(0, spreadDegrees);
}

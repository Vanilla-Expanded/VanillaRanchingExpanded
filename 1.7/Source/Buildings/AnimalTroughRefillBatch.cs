using System;

namespace VanillaRanchingExpanded
{
    internal sealed class AnimalTroughRefillBatch
    {
        internal const int CheckInterval = 2500;
        private const float RoundingTolerance = 0.000001f;
        internal float remainingNutrition;
        internal bool started;
        internal bool manual;
        internal int lastProgressTick = -1;
        internal int nextCheckTick = -1;
        internal bool Active => remainingNutrition > RoundingTolerance;

        internal void Approve(float missingNutrition, int now, bool manual = false)
        {
            remainingNutrition = Math.Max(0f, missingNutrition);
            started = false;
            this.manual = manual && Active;
            lastProgressTick = now;
        }

        internal bool IsStalled(int now, bool hasDeliveryJob)
        {
            return Active && !hasDeliveryJob && lastProgressTick >= 0 && now - lastProgressTick >= CheckInterval;
        }

        internal void Complete(int now)
        {
            remainingNutrition = 0f;
            started = false;
            manual = false;
            lastProgressTick = -1;
            nextCheckTick = now + CheckInterval;
        }

        internal void ClampToSpace(float space, int now)
        {
            if (!Active) return;
            remainingNutrition = Math.Min(remainingNutrition, Math.Max(0f, space));
            if (!Active) Complete(now);
        }

        internal void Delivered(float nutrition, int now)
        {
            remainingNutrition = Math.Max(0f, remainingNutrition - nutrition);
            lastProgressTick = now;
            if (!Active) Complete(now);
        }

        internal static int CountThatFits(float remaining, float perItem)
        {
            if (remaining <= 0f || perItem <= 0f || float.IsNaN(remaining) || float.IsNaN(perItem)) return 0;
            return (int)Math.Min(int.MaxValue, Math.Floor(((double)remaining + RoundingTolerance) / perItem));
        }

        internal static bool IsBetterDelivery(float nutrition, float distance, float bestNutrition, float bestDistance)
        {
            return nutrition > bestNutrition || (nutrition == bestNutrition && distance < bestDistance);
        }
    }
}

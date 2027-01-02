using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Flotsam;

namespace Ducks;

/// <summary>
/// The same hour as drift.asm, written twice in C#: as a plain loop and with .NET's SIMD types. All three do the same operations in the
/// same order, fused multiply-adds included, so every toy must be at exactly the same place afterwards; <c>check</c> compares them.
/// </summary>
static unsafe class Rivals
{
    /// <summary>The North Pole's row, and one place's part of the way around the world.</summary>
    const float Pole = Ocean.Rows - 1, Once = 1f / Ocean.Columns;

    /// <summary>One hour for every toy, one after the other.</summary>
    /// <param name="now">The sea at this hour.</param>
    /// <param name="rafts">The toys; changed in place.</param>
    /// <param name="count">How many rafts of eight.</param>
    public static void Loop(Sea* now, Raft* rafts, long count)
    {
        float part = now->Part, push = now->Push;
        for (Raft* raft = rafts; raft < rafts + count; raft++)
            for (int i = 0; i < 8; i++)
            {
                uint dice = raft->Dice[i];
                dice ^= dice << 13; dice ^= dice >> 17; dice ^= dice << 5;
                raft->Dice[i] = dice;
                if (raft->Ashore[i] != 0) continue;

                float x = raft->X[i], y = raft->Y[i], share = raft->Share[i];
                int column = (int)x, row = (int)y, place = (row * Ocean.Stride + column) * 4;
                float right = x - column, up = y - row;
                float moveX = MathF.FusedMultiplyAdd(share, At(now, place + 2, part, right, up), At(now, place, part, right, up));
                float moveY = MathF.FusedMultiplyAdd(share, At(now, place + 3, part, right, up), At(now, place + 1, part, right, up));
                moveX = MathF.FusedMultiplyAdd((short)dice * push, now->Stretch[row], moveX);
                moveY = MathF.FusedMultiplyAdd((int)dice >> 16, push, moveY);
                x += moveX;
                y += moveY;
                // Who crosses the North Pole goes on southwards, on the other side. And 720 places on is the same place again.
                if (y > Pole) (x, y) = (x + Ocean.Columns / 2, 2 * Pole - y);
                x = MathF.FusedMultiplyAdd(MathF.Floor(x * Once), -Ocean.Columns, x);
                // Who comes ashore lies where it last swam.
                if (now->Coast[(int)(y * 5) * Coast.Columns + (int)(x * 5)] != 0) raft->Ashore[i] = now->Hour;
                else (raft->X[i], raft->Y[i]) = (x, y);
            }
    }

    /// <summary>One of a place's four numbers at a toy: at this hour, then between south and north, then between west and east.</summary>
    /// <param name="now">The sea at this hour.</param>
    /// <param name="at">The number's index at the south-western place.</param>
    /// <param name="part">How much of the table's six hours is over.</param>
    /// <param name="right">How far east of that place the toy is, from 0 to 1.</param>
    /// <param name="up">How far north of it.</param>
    /// <returns>The number, in places an hour.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float At(Sea* now, int at, float part, float right, float up)
    {
        const int east = 4, north = Ocean.Stride * 4;
        float* table = now->Table + at, change = now->Change + at;
        float southWest = MathF.FusedMultiplyAdd(change[0], part, table[0]);
        float southEast = MathF.FusedMultiplyAdd(change[east], part, table[east]);
        float northWest = MathF.FusedMultiplyAdd(change[north], part, table[north]);
        float northEast = MathF.FusedMultiplyAdd(change[north + east], part, table[north + east]);
        float west = MathF.FusedMultiplyAdd(northWest - southWest, up, southWest);
        float eastern = MathF.FusedMultiplyAdd(northEast - southEast, up, southEast);
        return MathF.FusedMultiplyAdd(eastern - west, right, west);
    }

    /// <summary>One hour with .NET's SIMD types: eight toys at once, step for step what drift.asm does.</summary>
    /// <param name="now">The sea at this hour.</param>
    /// <param name="rafts">The toys; changed in place.</param>
    /// <param name="count">How many rafts of eight.</param>
    /// <exception cref="PlatformNotSupportedException">The processor has no AVX2 or no fused multiply-add.</exception>
    public static void Simd(Sea* now, Raft* rafts, long count)
    {
        var part = Vector256.Create(now->Part);
        var push = Vector256.Create(now->Push);
        var hour = Vector256.Create(now->Hour);
        var five = Vector256.Create(5f);
        var wide = Vector256.Create(Coast.Columns);
        var perRow = Vector256.Create(Ocean.Stride);
        var pole = Vector256.Create(Pole);
        var world = Vector256.Create((float)Ocean.Columns);
        var once = Vector256.Create(Once);
        float* table = now->Table, change = now->Change, stretch = now->Stretch;
        byte* coast = now->Coast;
        int* places = stackalloc int[8];
        float* rights = stackalloc float[8], ups = stackalloc float[8];

        for (Raft* raft = rafts; raft < rafts + count; raft++)
        {
            var x = Vector256.Load(raft->X);
            var y = Vector256.Load(raft->Y);
            var column = Avx.ConvertToVector256Int32WithTruncation(x);
            var row = Avx.ConvertToVector256Int32WithTruncation(y);
            (x - Avx.ConvertToVector256Single(column)).Store(rights);
            (y - Avx.ConvertToVector256Single(row)).Store(ups);
            ((row * perRow + column) << 2).Store(places);

            var toys04 = Vector256.Create(Around(table, change, places[0], part, rights[0], ups[0]), Around(table, change, places[4], part, rights[4], ups[4]));
            var toys15 = Vector256.Create(Around(table, change, places[1], part, rights[1], ups[1]), Around(table, change, places[5], part, rights[5], ups[5]));
            var toys26 = Vector256.Create(Around(table, change, places[2], part, rights[2], ups[2]), Around(table, change, places[6], part, rights[6], ups[6]));
            var toys37 = Vector256.Create(Around(table, change, places[3], part, rights[3], ups[3]), Around(table, change, places[7], part, rights[7], ups[7]));
            var current01 = Avx.UnpackLow(toys04, toys15);
            var wind01 = Avx.UnpackHigh(toys04, toys15);
            var current23 = Avx.UnpackLow(toys26, toys37);
            var wind23 = Avx.UnpackHigh(toys26, toys37);
            var currentX = Avx.UnpackLow(current01.AsDouble(), current23.AsDouble()).AsSingle();
            var currentY = Avx.UnpackHigh(current01.AsDouble(), current23.AsDouble()).AsSingle();
            var windX = Avx.UnpackLow(wind01.AsDouble(), wind23.AsDouble()).AsSingle();
            var windY = Avx.UnpackHigh(wind01.AsDouble(), wind23.AsDouble()).AsSingle();

            var share = Vector256.Load(raft->Share);
            var moveX = Fma.MultiplyAdd(share, windX, currentX);
            var moveY = Fma.MultiplyAdd(share, windY, currentY);

            var dice = Vector256.Load(raft->Dice);
            dice ^= dice << 13; dice ^= dice >>> 17; dice ^= dice << 5;
            dice.Store(raft->Dice);
            var east = dice.AsInt32() << 16 >> 16;
            var north = dice.AsInt32() >> 16;
            moveX = Fma.MultiplyAdd(Avx.ConvertToVector256Single(east) * push, Avx2.GatherVector256(stretch, row, 4), moveX);
            moveY = Fma.MultiplyAdd(Avx.ConvertToVector256Single(north), push, moveY);

            x += moveX;
            y += moveY;
            var over = Vector256.GreaterThan(y, pole);
            y = Vector256.ConditionalSelect(over, pole + pole - y, y);
            x += over & Vector256.Create(Ocean.Columns / 2f);
            x = Fma.MultiplyAddNegated(Avx.Floor(x * once), world, x);

            var cell = Avx.ConvertToVector256Int32WithTruncation(y * five) * wide + Avx.ConvertToVector256Int32WithTruncation(x * five);
            var water = Vector256.Equals(Avx2.GatherVector256((int*)coast, cell, 1) & Vector256.Create(0xFF), Vector256<int>.Zero);
            var hours = Vector256.Load(raft->Ashore);
            hours |= Vector256.AndNot(hour, water | Vector256.GreaterThan(hours, Vector256<int>.Zero));
            hours.Store(raft->Ashore);
            var ashore = Vector256.GreaterThan(hours, Vector256<int>.Zero).AsSingle();
            Vector256.ConditionalSelect(ashore, Vector256.Load(raft->X), x).Store(raft->X);
            Vector256.ConditionalSelect(ashore, Vector256.Load(raft->Y), y).Store(raft->Y);
        }
    }

    /// <summary>The sea around one toy: the four places it floats between, mixed by how near they are.</summary>
    /// <param name="table">The sea at the start of the six hours.</param>
    /// <param name="change">What becomes of it until their end.</param>
    /// <param name="place">The index of the south-western place's first number.</param>
    /// <param name="part">How much of the six hours is over.</param>
    /// <param name="right">How far east of that place the toy is, from 0 to 1.</param>
    /// <param name="up">How far north of it.</param>
    /// <returns>Current east, current north, wind east, wind north, in places an hour.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static Vector128<float> Around(float* table, float* change, int place, Vector256<float> part, float right, float up)
    {
        const int next = Ocean.Stride * 4;
        var southern = Fma.MultiplyAdd(Vector256.Load(change + place), part, Vector256.Load(table + place));
        var northern = Fma.MultiplyAdd(Vector256.Load(change + place + next), part, Vector256.Load(table + place + next));
        var both = Fma.MultiplyAdd(northern - southern, Vector256.Create(up), southern);
        return Fma.MultiplyAdd(both.GetUpper() - both.GetLower(), Vector128.Create(right), both.GetLower());
    }
}

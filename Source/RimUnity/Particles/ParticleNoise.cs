using System.Runtime.CompilerServices;

namespace RimUnity;

//以解析 Perlin 梯度构造连续 Curl 噪声；不依赖 Unity 原生噪声表。
internal static class ParticleNoise
{
    private const float InverseSqrtTwo = .7071067811865475f;
    // Fixed numeric constants, copied out by value. No writable view or scene
    // references escape; this table has no per-game state or invalidation needs.
    private static readonly Vector3[] gradients =
    {
        new(InverseSqrtTwo, InverseSqrtTwo, 0), new(-InverseSqrtTwo, InverseSqrtTwo, 0),
        new(InverseSqrtTwo, -InverseSqrtTwo, 0), new(-InverseSqrtTwo, -InverseSqrtTwo, 0),
        new(InverseSqrtTwo, 0, InverseSqrtTwo), new(-InverseSqrtTwo, 0, InverseSqrtTwo),
        new(InverseSqrtTwo, 0, -InverseSqrtTwo), new(-InverseSqrtTwo, 0, -InverseSqrtTwo),
        new(0, InverseSqrtTwo, InverseSqrtTwo), new(0, -InverseSqrtTwo, InverseSqrtTwo),
        new(0, InverseSqrtTwo, -InverseSqrtTwo), new(0, -InverseSqrtTwo, -InverseSqrtTwo)
    };

    //低、中质量复用势场，仍保留三个空间维度，分别只需求一组、两组梯度。
    internal static Vector3 Curl(Vector3 point, uint seed, ParticleSystemNoiseQuality quality)
    {
        // The JIT specializes the three value types. Unknown qualities retain Medium semantics.
        return quality switch
        {
            ParticleSystemNoiseQuality.Low => CurlFields<Low>(point, seed),
            ParticleSystemNoiseQuality.High => CurlFields<High>(point, seed),
            _ => CurlFields<Medium>(point, seed)
        };
    }

    private readonly struct Low { }
    private readonly struct Medium { }
    private readonly struct High { }

    private static Vector3 CurlFields<T>(Vector3 point, uint seed) where T : struct
    {
        int ix = Mathf.FloorToInt(point.x), iy = Mathf.FloorToInt(point.y), iz = Mathf.FloorToInt(point.z);
        Vector3 offset = new(point.x - ix, point.y - iy, point.z - iz);
        Vector3 fade = new(Fade(offset.x), Fade(offset.y), Fade(offset.z));
        Vector3 derivative = new(FadeDerivative(offset.x), FadeDerivative(offset.y), FadeDerivative(offset.z));
        uint x0 = unchecked((uint)ix * 73856093u), x1 = unchecked(x0 + 73856093u);
        uint y0 = unchecked((uint)iy * 19349663u), y1 = unchecked(y0 + 19349663u);
        uint z0 = unchecked((uint)iz * 83492791u), z1 = unchecked(z0 + 83492791u);
        float wx0 = 1 - fade.x, wx1 = fade.x, dx0 = -derivative.x, dx1 = derivative.x;
        float px0 = offset.x - 0, px1 = offset.x - 1;
        CurlSum sum = default;
        for (int z = 0; z < 2; z++)
        {
            float wz = z == 0 ? 1 - fade.z : fade.z, dz = z == 0 ? -derivative.z : derivative.z;
            float pz = offset.z - z;
            for (int y = 0; y < 2; y++)
            {
                float wy = y == 0 ? 1 - fade.y : fade.y, dy = y == 0 ? -derivative.y : derivative.y;
                float py = offset.y - y;
                uint yzSalt = (z == 0 ? z0 : z1) ^ (y == 0 ? y0 : y1);
                sum.Add<T>(x0 ^ yzSalt, seed, px0, py, pz, wx0, wy, wz, dx0, dy, dz);
                sum.Add<T>(x1 ^ yzSalt, seed, px1, py, pz, wx1, wy, wz, dx1, dy, dz);
            }
        }
        return sum.Result<T>();
    }

    // Accumulate in z/y/x order, keeping the original products left-associated.
    private struct CurlSum
    {
        private float xy, xz, yx, yz, zx, zy;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add<T>(uint salt, uint seed, float px, float py, float pz,
            float wx, float wy, float wz, float dx, float dy, float dz) where T : struct
        {
            uint mixed = seed ^ ParticleSystem.RandomSalt(salt);
            float weight = wx * wy * wz;
            Vector3 gx = LatticeGradient(mixed);
            float vx = gx.x * px + gx.y * py + gx.z * pz;
            xy += gx.y * weight + vx * wx * dy * wz;
            xz += gx.z * weight + vx * wx * wy * dz;
            if (typeof(T) != typeof(High))
                zx += gx.x * weight + vx * dx * wy * wz;
            if (typeof(T) == typeof(Low)) return;
            Vector3 gy = LatticeGradient(mixed ^ 0x68bc21ebu);
            float vy = gy.x * px + gy.y * py + gy.z * pz;
            yx += gy.x * weight + vy * dx * wy * wz;
            yz += gy.z * weight + vy * wx * wy * dz;
            if (typeof(T) == typeof(High))
            {
                Vector3 gz = LatticeGradient(mixed ^ 0x02e5be93u);
                float vz = gz.x * px + gz.y * py + gz.z * pz;
                zx += gz.x * weight + vz * dx * wy * wz;
                zy += gz.y * weight + vz * wx * dy * wz;
            }
        }

        internal readonly Vector3 Result<T>() where T : struct
            => typeof(T) == typeof(Low)
                ? new Vector3(xy - xz, xz - zx, zx - xy) * InverseSqrtTwo
                : new Vector3((typeof(T) == typeof(High) ? zy : xy) - yz, xz - zx, yx - xy) * InverseSqrtTwo;
    }

    //五次插值让格点边界的一阶、二阶导数连续。
    private static float Fade(float value) => value * value * value * (value * (value * 6 - 15) + 10);

    //五次插值的解析导数。
    private static float FadeDerivative(float value) => 30 * value * value * (value - 1) * (value - 1);

    //使用现有确定性哈希选择十二个单位梯度，不推进发射器随机序列。
    private static Vector3 LatticeGradient(uint mixed) => gradients[GradientIndex(ParticleSystem.MixRandom(mixed))];

    // Scaling a 24-bit integer by 2^-24 is exact. Fold that scale into the table size.
    private static int GradientIndex(uint v) => (int)((v & 0xFFFFFFu) * (12f / 16777216f));
}

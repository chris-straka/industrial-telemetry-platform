namespace Industrial.Sensor.Emulator;

/// <summary>The live emulator and seeded detector replay use the same fault cadence.</summary>
internal static class TemperatureSimulation
{
    public const double Dropout = -999;
    public const double Overheat = 245;

    public static double Sample(long sequence, Random random) =>
        sequence % 10 == 0 ? Dropout
        : sequence % 7 == 0 ? Overheat
        : random.NextDouble() * 40 + 70;
}

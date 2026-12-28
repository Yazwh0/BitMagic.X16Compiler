using BitMagic.Common;

namespace BitMagic.Machines;

// What the kernal expects of a 65816. From the X16 Programmer's Reference Guide, "65C816 support" in the KERNAL chapter.
internal static class CommanderX16Kernal
{
    private const int FirstRoutine = 0xfea8;
    private const int LastRoutine = 0xfff3;

    // the only one with 16 bit parameters. What the registers are after it depends on which of its functions was called
    private const int ExtApi16 = 0xfea8;

    // it has a version for the 65816 that keeps 16 bit registers, which the kernal uses itself. What it calls might not want
    // them, but that isn't known. The guide doesn't say this
    private const int JsrFar = 0xff6e;

    public static RoutineSettings? GetRoutineSettings(ICpu cpu, int address)
    {
        if (address is < FirstRoutine or > LastRoutine)
            return null;

        if (address == ExtApi16)
        {
            return CpuSettings.Find(cpu.Settings, "a16") is { } a16 ?
                new RoutineSettings(CpuSettings.Unknown(cpu.Settings).With(a16.Setting, a16.Value), null) : null;
        }

        if (address == JsrFar)
            return new RoutineSettings(CpuSettings.Unknown(cpu.Settings), null);

        // it's 65C02 code, so everything has to be as the CPU starts
        var settings = CpuSettings.Default(cpu.Settings);
        return new RoutineSettings(settings, settings);
    }
}

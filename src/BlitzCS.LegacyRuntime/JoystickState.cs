namespace BlitzCS.LegacyRuntime;

/// <summary>Per-device state. Hosts feed zero-based hardware events. BASIC buttons start at one.</summary>
public sealed class JoystickState(bool gamepad = true)
{
    public int Type { get; } = gamepad ? 1 : 2;
    private readonly bool[] down = new bool[256];
    private readonly int[] hits = new int[256];
    private readonly Queue<int> presses = new(32);
    private readonly float[] axes = new float[8];
    public int Hat { get; private set; } = -1;

    public void Button(int index, bool pressed, bool initial = false)
    {
        if ((uint)index >= 255 || down[index + 1] == pressed) return;
        int button = index + 1;
        down[button] = pressed;
        if (!pressed || initial) return;
        if (hits[button] < int.MaxValue) hits[button]++;
        if (presses.Count < 32) presses.Enqueue(button);
    }

    public void SetHat(int mask) => Hat = mask switch
    {
        1 => 0, 3 => 45, 2 => 90, 6 => 135, 4 => 180, 12 => 225, 8 => 270, 9 => 315, _ => -1
    };
    public void SetAxis(int index, float value)
    {
        if ((uint)index < axes.Length) axes[index] = Math.Clamp(value, -1f, 1f);
    }
    public float Axis(int index) => axes[index];
    public static int Direction(float axis) => axis < -1f / 3 ? -1 : axis > 1f / 3 ? 1 : 0;
    public int Down(int button) => (uint)button < down.Length && down[button] ? 1 : 0;
    public int Hit(int button)
    {
        if ((uint)button >= hits.Length) return 0;
        int count = hits[button];
        hits[button] = 0;
        return count;
    }
    public int Get() => presses.TryDequeue(out var button) ? button : 0;
    public void Flush()
    {
        Array.Clear(hits);
        presses.Clear();
    }
}

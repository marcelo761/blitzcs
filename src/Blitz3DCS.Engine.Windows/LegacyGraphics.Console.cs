using Blitz3DCS.Engine;
using static Blitz3DCS.Windowing.LegacyInput;

namespace Blitz3DCS.Engine.Windows;

public static partial class LegacyGraphics
{
    private static readonly TextCursor Cursor = new();

    public static void Locate(int x, int y) => Cursor.Locate(x, y, GraphicsWidth(), GraphicsHeight());

    public static void Write(string text)
    {
        if (GraphicsWidth() == 0) { Console.Write(text); return; }
        Cursor.Write(text, StringWidth, (x, y, s) => Text(x, y, s));
    }

    public static string Input(string prompt = "")
    {
        if (GraphicsWidth() == 0) { Console.Write(prompt); return Console.ReadLine() ?? ""; }
        int saved = GraphicsBuffer(), background = 0;
        try
        {
            SetBuffer(BackBuffer());
            Write(prompt);
            background = CreateImage(GraphicsWidth(), GraphicsHeight());
            HandleImage(background, 0, 0);
            GrabImage(background, 0, 0);
            return Cursor.ReadLine(WaitKey, (line, caret) =>
            {
                DrawBlock(background, 0, 0);
                Text(Cursor.X, Cursor.Y, line);
                if (caret >= 0) Rect(Cursor.X + StringWidth(line[..caret]), Cursor.Y, 1, FontHeight());
                Flip();
            }, FontHeight());
        }
        finally
        {
            if (background != 0) FreeImage(background);
            SetBuffer(saved);
        }
    }
}

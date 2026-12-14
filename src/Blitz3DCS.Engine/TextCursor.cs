using System.Text;

namespace Blitz3DCS.Engine;

/// <summary>Line editing using the character codes returned by WaitKey.</summary>
public sealed class TextCursor
{
    public int X { get; private set; }
    public int Y { get; private set; }

    public void Locate(int x, int y, int width, int height)
    {
        X = Math.Clamp(x, 0, width);
        Y = Math.Clamp(y, 0, height);
    }

    public void Write(string text, Func<string, int> measure, Action<int, int, string> draw)
    {
        draw(X, Y, text);
        X += measure(text);
    }

    public string ReadLine(Func<int> wait, Action<string, int> redraw, int lineHeight)
    {
        var line = new StringBuilder();
        int cursor = 0;
        while (true)
        {
            redraw(line.ToString(), cursor);
            int key = wait();
            switch (key)
            {
                case 1: cursor = 0; break;
                case 2: cursor = line.Length; break;
                case 4 when cursor < line.Length: line.Remove(cursor, 1); break;
                case 8 when cursor > 0: line.Remove(--cursor, 1); break;
                case 13:
                    redraw(line.ToString(), -1);
                    X = 0;
                    Y += lineHeight;
                    return line.ToString();
                case 30 when cursor < line.Length: cursor++; break;
                case 31 when cursor > 0: cursor--; break;
                case >= 32 and <= 255:
                    line.Insert(cursor++, CodePagesEncodingProvider.Instance.GetEncoding(1252)!
                        .GetString([(byte)key]));
                    break;
            }
        }
    }
}

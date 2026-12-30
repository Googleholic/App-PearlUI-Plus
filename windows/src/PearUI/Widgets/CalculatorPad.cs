using System.Globalization;
using PearUI.Launcher;

namespace PearUI.Widgets;

/// <summary>What the keys of the Calculator widget do. The sums themselves are search's (<see cref="Calculator"/>). Plain C# so the tests can link it.</summary>
internal sealed class CalculatorPad
{
    private const string Signs = "+-×÷";
    private const int Longest = 60;
    private bool _answered;   // the text is an answer: a digit starts a new sum, a sign goes on with it

    /// <summary>The sum as it is typed.</summary>
    public string Text { get; private set; } = "";

    /// <summary>What it comes to so far, or "" while it is not a whole sum.</summary>
    public string Answer => Calculator.TryCalculate(Text) ?? "";

    /// <summary>The last sums, newest first, as "2+3 = 5".</summary>
    public List<string> Before { get; } = new();

    /// <summary>It was typed with the keyboard.</summary>
    public void Type(string text)
    {
        if (text == Text) return;
        Text = text ?? "";
        _answered = false;
    }

    /// <param name="key">A digit, ".", "+", "-", "×", "÷", "=", "C" (clear) or "⌫".</param>
    public void Press(string key)
    {
        switch (key)
        {
            case "C": Text = ""; _answered = false; return;
            case "⌫": Text = _answered || Text.Length == 0 ? "" : Text[..^1]; _answered = false; return;
            case "=": Equal(); return;
        }
        if (key is not { Length: 1 }) return;
        char c = key[0];
        if (Signs.Contains(c)) Sign(c);
        else if (char.IsAsciiDigit(c) || c == '.') Digit(c);
    }

    private void Digit(char c)
    {
        if (_answered) { Text = ""; _answered = false; }
        if (Text.Length >= Longest) return;
        if (c == '.')
        {
            int from = Text.Length;
            while (from > 0 && (char.IsAsciiDigit(Text[from - 1]) || Text[from - 1] == '.')) from--;
            string number = Text[from..];
            if (number.Contains('.')) return;
            if (number.Length == 0) Text += "0";
        }
        Text += c;
    }

    private void Sign(char c)
    {
        _answered = false;
        string start = Text.TrimEnd();
        // The last sign is the one that counts; only a minus may follow another ("3×-2").
        if (c != '-' || start.EndsWith('-') || start.EndsWith('+')) while (start.Length > 0 && Signs.Contains(start[^1])) start = start[..^1];
        if (start.Length == 0 && c != '-' || start.Length >= Longest) { Text = start; return; }
        Text = start + c;
    }

    private void Equal()
    {
        if (Calculator.TryCalculate(Text) is not { } answer) return;
        Before.Insert(0, Text.Trim() + " = " + answer);
        if (Before.Count > 3) Before.RemoveAt(3);
        Text = Plain(answer);
        _answered = true;
    }

    /// <summary>An answer as a number to go on with: it is shown the way this country writes numbers, and a sum is written with a point.</summary>
    internal static string Plain(string answer) =>
        double.TryParse(answer, NumberStyles.Number, CultureInfo.CurrentCulture, out double n) ? n.ToString("0.##########", CultureInfo.InvariantCulture) : answer;
}

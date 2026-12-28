using System.Globalization;

namespace Mangosteen.Core.Media;

/// <summary>
/// A formula of time, written once and used twice: evaluated for the preview, and printed as an FFmpeg expression for
/// the video, so the saved video moves exactly as the preview showed.
/// </summary>
public abstract record MotionExpr
{
    public abstract double At(double time);

    /// <summary>The formula in FFmpeg's syntax, with a decimal point whatever the system's language.</summary>
    public abstract string FFmpeg { get; }

    public static readonly MotionExpr Time = new TimeValue();

    public static implicit operator MotionExpr(double value) => new Constant(value);

    public static MotionExpr operator +(MotionExpr a, MotionExpr b) => new Binary('+', a, b);
    public static MotionExpr operator -(MotionExpr a, MotionExpr b) => new Binary('-', a, b);
    public static MotionExpr operator *(MotionExpr a, MotionExpr b) => new Binary('*', a, b);
    public static MotionExpr operator /(MotionExpr a, MotionExpr b) => new Binary('/', a, b);

    /// <summary>The remainder with the dividend's sign, as both C#'s % and FFmpeg's mod give it.</summary>
    public static MotionExpr Mod(MotionExpr a, MotionExpr b) => new Remainder(a, b);
    public static MotionExpr Abs(MotionExpr a) => new Function("abs", Math.Abs, a);
    public static MotionExpr Sin(MotionExpr a) => new Function("sin", Math.Sin, a);
    public static MotionExpr Cos(MotionExpr a) => new Function("cos", Math.Cos, a);
    public static MotionExpr Floor(MotionExpr a) => new Function("floor", Math.Floor, a);

    /// <summary>1 → 0 → 1 as x goes 0 → 1 → 2, repeating: a bounce.</summary>
    public static MotionExpr Triangle(MotionExpr x) => Abs(Mod(x, 2) - 1);

    private sealed record Constant(double Value) : MotionExpr
    {
        public override double At(double time) => Value;
        public override string FFmpeg
        {
            get
            {
                var text = Value.ToString("0.0000", CultureInfo.InvariantCulture);
                return Value < 0 ? $"({text})" : text;
            }
        }
    }

    private sealed record TimeValue : MotionExpr
    {
        public override double At(double time) => time;
        public override string FFmpeg => "t";
    }

    private sealed record Binary(char Sign, MotionExpr A, MotionExpr B) : MotionExpr
    {
        public override double At(double time) => Sign switch
        {
            '+' => A.At(time) + B.At(time),
            '-' => A.At(time) - B.At(time),
            '*' => A.At(time) * B.At(time),
            _ => A.At(time) / B.At(time),
        };

        public override string FFmpeg => $"({A.FFmpeg}{Sign}{B.FFmpeg})";
    }

    private sealed record Remainder(MotionExpr A, MotionExpr B) : MotionExpr
    {
        public override double At(double time) => A.At(time) % B.At(time);
        public override string FFmpeg => $"mod({A.FFmpeg},{B.FFmpeg})";
    }

    private sealed record Function(string Name, Func<double, double> Apply, MotionExpr A) : MotionExpr
    {
        public override double At(double time) => Apply(A.At(time));
        public override string FFmpeg => $"{Name}({A.FFmpeg})";
    }
}

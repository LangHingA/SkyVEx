using Avalonia.Animation.Easings;

namespace SkyVEx.Desktop;

public sealed class SettingsStarEasing : Easing
{
    public override double Ease(double progress)
    {
        const double turn = .60;
        const double overshoot = .20;
        if (progress <= turn)
            return (1 + overshoot) * (1 - Math.Cos(Math.PI * progress / turn)) / 2;

        double settle = (progress - turn) / (1 - turn);
        double envelope = (1 + Math.Cos(Math.PI * settle)) / 2;
        return 1 + overshoot * envelope * Math.Cos(1.5 * Math.PI * settle);
    }
}

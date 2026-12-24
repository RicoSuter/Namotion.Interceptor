namespace HomeBlaze.Energy.Tests.Testing;

/// <summary>
/// Calculates the two houses of the results a second time, in a simple way and without any code of the library. It only knows cars that charge at once
/// whenever the energy manager is not active, and at most one car per charger and time.
/// </summary>
internal sealed class RecalculatedHouse
{
    private const double StepHours = 1d / 120d;
    private const double Capacity = 8000d;
    private const double Reserve = 800d;
    private const double MaximumPower = 4000d;

    // Of one direction, 0.81 for both.
    private const double Efficiency = 0.9d;

    private readonly double[] _got;
    private readonly double[] _recorded;
    private double _stored;

    /// <param name="batteryLevel">The first recorded level from 0 to 1.</param>
    /// <param name="chargerCount">The number of chargers.</param>
    public RecalculatedHouse(double batteryLevel, int chargerCount)
    {
        _stored = batteryLevel * Capacity;
        (_got, _recorded) = (new double[chargerCount], new double[chargerCount]);
    }

    public double Cost { get; private set; }

    public double BatteryChange { get; private set; }

    public double MissingEnergy { get; private set; }

    /// <summary>The energy of all cars in Wh.</summary>
    public double ChargedEnergy { get; private set; }

    /// <param name="sun">The power of the sun in W.</param>
    /// <param name="house">The consumption without the cars in W.</param>
    /// <param name="prices">The prices per kWh.</param>
    /// <param name="cars">The car at each charger, or null.</param>
    /// <param name="recordedPowers">What they really drew in W.</param>
    /// <param name="followsRecording">Whether the manager is active, in the house that has one.</param>
    public void Step(double sun, double house, (double Import, double Export) prices, (double Energy, double Power)?[] cars, double[] recordedPowers, bool followsRecording)
    {
        var consumption = house;
        for (var index = 0; index < cars.Length; index++)
        {
            if (cars[index] is not { } car)
            {
                continue;
            }

            // It does the same as the real car, and makes up for what it lacks while that one does not charge.
            var isFollowing = followsRecording && (recordedPowers[index] >= 500d || _recorded[index] <= _got[index] + 1d);
            var power = Math.Min(isFollowing ? recordedPowers[index] : car.Power, (car.Energy - _got[index]) / StepHours);
            _got[index] += power * StepHours;
            _recorded[index] += recordedPowers[index] * StepHours;
            ChargedEnergy += power * StepHours;
            consumption += power;
        }

        var left = sun - consumption;
        if (left > 0d)
        {
            var taken = Math.Min(Math.Min(left, MaximumPower), (Capacity - _stored) / Efficiency / StepHours);
            Store(taken * Efficiency * StepHours);
            Cost -= (left - taken) * StepHours / 1000d * prices.Export;
        }
        else
        {
            var given = Math.Min(Math.Min(-left, MaximumPower), Math.Max(0d, _stored - Reserve) * Efficiency / StepHours);
            Store(-given / Efficiency * StepHours);
            Cost += (-left - given) * StepHours / 1000d * prices.Import;
        }
    }

    /// <summary>Lets the car of a charger leave.</summary>
    public void Leave(int charger, double wantedEnergy)
    {
        MissingEnergy += wantedEnergy - _got[charger];
        (_got[charger], _recorded[charger]) = (0d, 0d);
    }

    private void Store(double energy)
    {
        _stored += energy;
        BatteryChange += energy;
    }
}

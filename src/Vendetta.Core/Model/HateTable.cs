using System;
using Newtonsoft.Json;

namespace Vendetta.Core.Model;

/// <summary>Hate from 0 to 100 toward each protagonist slot, plus the masked player.</summary>
public sealed class HateTable
{
    public const double Min = 0.0;
    public const double Max = 100.0;

    public double P1 { get; set; }

    public double P2 { get; set; }

    public double Masked { get; set; }

    public double Get(ProtagonistSlot slot) => slot switch
    {
        ProtagonistSlot.P1 => P1,
        ProtagonistSlot.P2 => P2,
        ProtagonistSlot.Masked => Masked,
        _ => throw new ArgumentOutOfRangeException(nameof(slot)),
    };

    public void Set(ProtagonistSlot slot, double value)
    {
        double clamped = Clamp(value);
        switch (slot)
        {
            case ProtagonistSlot.P1:
                P1 = clamped;
                break;
            case ProtagonistSlot.P2:
                P2 = clamped;
                break;
            case ProtagonistSlot.Masked:
                Masked = clamped;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(slot));
        }
    }

    public void Add(ProtagonistSlot slot, double delta) => Set(slot, Get(slot) + delta);

    /// <summary>Highest hate among the three slots.</summary>
    [JsonIgnore]
    public double Highest => Math.Max(P1, Math.Max(P2, Masked));

    /// <summary>Lowers every slot by the same amount, never below zero.</summary>
    public void Decay(double amount)
    {
        P1 = Clamp(P1 - amount);
        P2 = Clamp(P2 - amount);
        Masked = Clamp(Masked - amount);
    }

    private static double Clamp(double value) => value < Min ? Min : (value > Max ? Max : value);
}

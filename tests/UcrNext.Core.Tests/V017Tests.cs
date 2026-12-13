namespace UcrNext.Core.Tests;

/// <summary>v0.17: new panel control kinds, calibration and ready-made layouts.</summary>
public class PanelV017Tests
{
    private static PanelLink Axis(int sign = 1) => new() { Part = "Axis", Input = new InputRef("fake:d", InputKind.Axis, 0, "Z"), Sign = sign };

    [Fact]
    public void Analog_stick_needs_x_and_y_but_its_button_is_optional()
    {
        var c = new PanelControl { Id = "S", Kind = PanelControlKind.AnalogStick };
        Assert.Equal(new[] { "X", "Y", "Press" }, c.Parts);
        c.Links.Add(new PanelLink { Part = "X", Input = new InputRef("fake:d", InputKind.Axis, 0, "X") });
        Assert.False(c.IsLinked);
        c.Links.Add(new PanelLink { Part = "Y", Input = new InputRef("fake:d", InputKind.Axis, 1, "Y") });
        Assert.True(c.IsLinked);
        Assert.True(PanelControl.IsAnalog(PanelControlKind.AnalogStick, "X"));
        Assert.False(PanelControl.IsAnalog(PanelControlKind.AnalogStick, "Press"));
        Assert.Equal(new[] { "Axis" }, PanelControl.PartsOf(PanelControlKind.Pedal));
    }

    [Fact]
    public void Calibrated_stick_reaches_full_deflection_even_with_a_short_range()
    {
        var l = Axis();
        l.Min = -0.7; l.Max = 0.8; l.Rest = 0.05;
        Assert.Equal(0, l.Centred(0.05), 9);
        Assert.Equal(1, l.Centred(0.8), 9);
        Assert.Equal(-1, l.Centred(-0.7), 9);
        Assert.Equal(0.5, l.Centred(0.425), 9);
        Assert.Equal(1, l.Centred(1), 9); // beyond the calibrated end: clamped
        l.Sign = -1;
        Assert.Equal(-1, l.Centred(0.8), 9);
        Assert.Equal(0.75, l.RangeUsed!.Value, 9);
    }

    [Fact]
    public void Uncalibrated_values_pass_through()
    {
        var l = Axis();
        Assert.Equal(0.3, l.Centred(0.3), 9);
        Assert.Equal(0.5, l.Travel(0), 9);       // -1 released … +1 pressed
        l.Sign = -1;
        Assert.Equal(1, l.Travel(-1), 9);        // pressed towards -1
        Assert.Null(l.RangeUsed);
    }

    [Fact]
    public void Pedal_travel_uses_the_rest_position_and_works_both_ways()
    {
        var l = Axis();
        l.Min = -1; l.Max = 0.6; l.Rest = -1;    // released at -1, only reaches 0.6
        Assert.Equal(0, l.Travel(-1), 9);
        Assert.Equal(1, l.Travel(0.6), 9);
        Assert.Equal(0.5, l.Travel(-0.2), 9);
        var inverted = Axis();
        inverted.Min = -0.9; inverted.Max = 1; inverted.Rest = 1; // released at +1
        Assert.Equal(0, inverted.Travel(1), 9);
        Assert.Equal(1, inverted.Travel(-0.9), 9);
    }

    [Fact]
    public void New_kinds_and_calibration_survive_saving()
    {
        var layout = new PanelLayout();
        var pedal = new PanelControl { Id = "GAS", Kind = PanelControlKind.Pedal, Links = { Axis() } };
        pedal.Links[0].Min = -1; pedal.Links[0].Max = 0.9; pedal.Links[0].Rest = -1;
        layout.Controls.Add(pedal);
        layout.Controls.Add(new PanelControl { Id = "JOY", Kind = PanelControlKind.Joystick, Ways = 4 });
        var json = layout.ToJson();
        Assert.Contains("\"Pedal\"", json);
        var back = PanelLayout.FromJson(json);
        Assert.Equal(PanelControlKind.Pedal, back.Find("GAS")!.Kind);
        Assert.Equal(0.9, back.Find("GAS")!.Links[0].Max);
        Assert.Equal(4, back.Find("JOY")!.Ways);
        // Uncalibrated links write no calibration fields.
        Assert.DoesNotContain("\"Rest\"", new PanelLayout { Controls = { new PanelControl { Id = "B", Links = { Axis() } } } }.ToJson());
    }

    [Fact]
    public void Old_panel_files_load_with_8_way_joysticks()
    {
        var old = PanelLayout.FromJson("""{ "Controls": [ { "Id": "P1_JOY", "Kind": "Joystick", "X": 10, "Y": 10 } ] }""");
        Assert.Equal(8, old.Find("P1_JOY")!.Ways);
    }

    [Fact]
    public void Templates_have_unique_ids_and_keep_links_when_applied()
    {
        foreach (var tp in PanelTemplates.All)
        {
            var l = tp.Build();
            Assert.NotEmpty(l.Controls);
            Assert.Equal(l.Controls.Count, l.Controls.Select(c => c.Id).Distinct().Count());
            Assert.All(l.Controls, c => Assert.InRange(c.X, 0, l.Width));
            Assert.All(l.Controls, c => Assert.InRange(c.Y, 0, l.Height));
        }
        var panel = new PanelLayout();
        panel.Controls.Add(new PanelControl { Id = "A", Links = { new PanelLink { Part = "Press", Input = new InputRef("fake:pad", InputKind.Button, 0, "A") } } });
        panel.MergeFrom(PanelTemplates.All.Single(t => t.Name == "Xbox controller").Build());
        Assert.Single(panel.Find("A")!.Links);
        Assert.Equal(PanelControlKind.AnalogStick, panel.Find("LS")!.Kind);
    }

    [Fact]
    public void Calibrated_axis_counts_as_active_away_from_rest()
    {
        var l = Axis();
        l.Min = -1; l.Max = 1; l.Rest = 0.1;
        Assert.False(PanelControl.IsActive(l, 0.15));
        Assert.True(PanelControl.IsActive(l, 0.5));
    }
}

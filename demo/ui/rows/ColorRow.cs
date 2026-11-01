using Godot;
using Ocean.Core.Parameters;
using Vector3N = System.Numerics.Vector3;

namespace OceanDemo.UI;

public partial class ColorRow : HBoxContainer, IParameterRow
{
    Parameter _p;
    ColorPickerButton _picker;
    bool _editing;

    public void Bind(Parameter p)
    {
        _p = p;
        GetNode<Label>("Label").Text = p.Label;
        _picker = GetNode<ColorPickerButton>("Picker");
        _picker.ColorChanged += Edit;
        _p.Changed += Sync;
        Sync();
    }

    public override void _ExitTree()
    {
        if (_p != null) _p.Changed -= Sync;
    }

    // Writing the value back into the picker mid-drag re-derives its hue/saturation from RGB, which snaps the cursor
    // (hue is undefined at grey/black, and the config rounds the stored colour). The picker already shows its own edit.
    void Edit(Color c)
    {
        _editing = true;
        _p.Set(new Vector3N(c.R, c.G, c.B));
        _editing = false;
    }

    void Sync()
    {
        if (_editing) return;
        var v = (Vector3N)_p.Value;
        _picker.Color = new Color(v.X, v.Y, v.Z);
    }
}

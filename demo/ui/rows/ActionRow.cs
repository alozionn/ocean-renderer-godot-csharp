using Godot;

namespace Ocean;

public partial class ActionRow : Button, IParameterRow
{
    public void Bind(Parameter p)
    {
        Text = p.Label;
        Pressed += p.Invoke;
    }
}

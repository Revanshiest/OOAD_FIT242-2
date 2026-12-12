namespace Game.Tests;

public sealed class RepairCommand(IRepairable hull, int repairAmount) : ICommand
{
    public RepairCommand(IRepairable hull) : this(hull, 1)
    {
    }

    public void Execute() => hull.Repair(repairAmount);
}

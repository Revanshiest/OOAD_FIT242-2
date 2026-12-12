namespace Game.Tests;

public interface IRepairable : IHullStatus
{
    int HullIntegrity { get; set; }
    void Repair(int amount);
}

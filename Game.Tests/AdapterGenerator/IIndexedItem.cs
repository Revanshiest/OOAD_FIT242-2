using Game.AdapterGenerator;
using Game.Commands;
using Game.IoC;

namespace Game.Tests;

public interface IIndexedItem
{
    string this[int index] { get; set; }
}

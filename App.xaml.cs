using System.Windows;

namespace MemoryCleanerApp;

public partial class App : Application
{
    internal MemoryCleanerService Memory { get; } = new();
}

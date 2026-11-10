using System.Diagnostics;
namespace WolvenKit.Application;

public interface IWorkerLauncher { ProcessStartInfo Create(string workerDll, string archivePath); }

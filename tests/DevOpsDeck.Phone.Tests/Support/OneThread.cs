// The app reads from the UI thread, and every read comes back there, one at a time: its state has no locks. A test has no such
// thread by itself. Then two reads came back at once, and wrote one dictionary together.
[assembly: TUnit.Core.Executors.TestExecutor<DedicatedThreadExecutor>]

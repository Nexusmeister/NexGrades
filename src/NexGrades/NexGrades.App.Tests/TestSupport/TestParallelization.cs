// WPF allows one Application per process and its resources are not thread safe. Test classes that load views on
// different threads (the shared STA thread, StaTestRunner threads) race on those shared resources when run in
// parallel, which showed up as intermittent XamlParseExceptions. The suite is small, so run it serially.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

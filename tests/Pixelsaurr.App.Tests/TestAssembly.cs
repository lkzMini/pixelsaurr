// The view models read the process-wide Localizer, which some tests switch between languages; running the test
// classes one after another keeps a language switch in one class from leaking into another.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

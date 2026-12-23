namespace TextLens
{
    internal sealed class ModelChoice
    {
        public string Id { get; private set; }
        public string Label { get; private set; }
        public bool CanRewrite { get; private set; }
        internal int OutputLimit { get; private set; }

        internal ModelChoice(string id, string label, bool canRewrite = true, int outputLimit = 0)
        {
            Id = id;
            Label = label;
            CanRewrite = canRewrite;
            OutputLimit = outputLimit;
        }

        public override string ToString()
        {
            return Label;
        }
    }
}

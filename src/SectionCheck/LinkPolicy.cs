namespace SectionCheck
{
    internal static class LinkPolicy
    {
        public static bool RequiredForHost(bool nested, bool overlay, bool includeNestedOverlays)
        {
            return !nested || !overlay || includeNestedOverlays;
        }
    }
}

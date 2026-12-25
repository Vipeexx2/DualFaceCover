// Small pieces of newer .NET that the game's Mono runtime doesn't have.

#if !NET
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit;

    [AttributeUsage(AttributeTargets.All)]
    internal sealed class RequiredMemberAttribute : Attribute;

    [AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
    internal sealed class CompilerFeatureRequiredAttribute(string featureName) : Attribute
    {
        public string FeatureName { get; } = featureName;
    }
}

namespace DualFaceCover.Client
{
    internal static class LinqExtras
    {
        public static IEnumerable<T> DistinctBy<T, TKey>(this IEnumerable<T> source, Func<T, TKey> key)
        {
            var seen = new HashSet<TKey>();
            return source.Where(item => seen.Add(key(item)));
        }

        public static T? MinBy<T>(this IEnumerable<T> source, Func<T, float> key) where T : class
        {
            T? best = null;
            var lowest = float.PositiveInfinity;
            foreach (var item in source)
            {
                var value = key(item);
                if (best == null || value < lowest)
                {
                    (best, lowest) = (item, value);
                }
            }

            return best;
        }
    }
}
#endif

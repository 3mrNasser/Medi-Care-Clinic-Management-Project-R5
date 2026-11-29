using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Localization;

namespace MediCare.Web.Localization;

/// <summary>
/// The site's IStringLocalizer&lt;SharedResource&gt; (L["..."] in the views). Same as the built-in one, except the
/// lookup ignores case: a .resx file can't hold two keys that differ only in case, and the views use both
/// "Log In" (landing page button) and "Log in" (form) for the same Arabic text.
/// </summary>
public sealed class SharedLocalizer : IStringLocalizer<SharedResource>
{
    private readonly IStringLocalizer _inner;
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, string>> _byCulture = new();

    public SharedLocalizer(IStringLocalizerFactory factory) => _inner = factory.Create(typeof(SharedResource));

    public LocalizedString this[string name] => Find(name, null);

    public LocalizedString this[string name, params object[] arguments] => Find(name, arguments);

    public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => _inner.GetAllStrings(includeParentCultures);

    private LocalizedString Find(string name, object[]? arguments)
    {
        var found = Strings().TryGetValue(name, out var value);
        var text = value ?? name;
        if (arguments is { Length: > 0 })
            text = string.Format(CultureInfo.CurrentCulture, text, arguments);
        return new LocalizedString(name, text, resourceNotFound: !found);
    }

    private IReadOnlyDictionary<string, string> Strings() =>
        _byCulture.GetOrAdd(CultureInfo.CurrentUICulture.Name, _ =>
        {
            var strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in _inner.GetAllStrings(includeParentCultures: true))
                strings.TryAdd(s.Name, s.Value);
            return strings;
        });
}

using NootBook.Application.Library;

namespace NootBook.Desktop.ViewModels;

/// <summary>
/// Shelf categories belong to a whole series or course, not to single episodes: every member of a group
/// shares one category so the group appears in exactly one shelf section.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Known category names, for pickers.</summary>
    internal IReadOnlyList<string> CategoryNames => Notebooks.Select(entry => entry.Category).OfType<string>()
        .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToArray();

    /// <summary>The category of an existing series or course, used to pre-fill a new episode.</summary>
    internal string? GroupCategory(Guid groupId) => Notebooks
        .Where(entry => entry.MediaDetails?.GroupId == groupId && entry.Category is not null)
        .MaxBy(entry => entry.LastOpenedAt)?.Category;

    /// <summary>Reads the library and repairs groups whose members disagree on their category.</summary>
    /// <remarks>The most recently opened member that has a category wins, so a new uncategorised episode joins its series.</remarks>
    private async Task<IReadOnlyList<LibraryEntry>> ListLibraryAsync()
    {
        var entries = await services.Library.ListAsync();
        var changed = false;
        foreach (var group in entries.Where(entry => GroupKey(entry) is not null).GroupBy(entry => GroupKey(entry)!.Value))
        {
            var category = group.Where(entry => entry.Category is not null).MaxBy(entry => entry.LastOpenedAt)?.Category;
            foreach (var entry in group.Where(entry => !string.Equals(entry.Category, category, StringComparison.Ordinal)))
            {
                await services.Library.UpdateOrganizationAsync(entry with { Category = category });
                changed = true;
            }
        }
        return changed ? await services.Library.ListAsync() : entries;
    }

    /// <summary>Applies a category chosen on one notebook to every member of its series or course.</summary>
    private async Task ApplyGroupCategoryAsync(LibraryEntry changedEntry, string? category)
    {
        if (GroupKey(changedEntry) is not { } key)
            return;
        foreach (var entry in await services.Library.ListAsync())
        {
            if (entry.Directory != changedEntry.Directory && GroupKey(entry) == key &&
                !string.Equals(entry.Category, category, StringComparison.Ordinal))
                await services.Library.UpdateOrganizationAsync(entry with { Category = category });
        }
    }

    /// <summary>Gives a freshly created notebook the category picked in the create form.</summary>
    private async Task ApplyNewNotebookCategoryAsync(string directory, string? category)
    {
        category = string.IsNullOrWhiteSpace(category) ? null : category.Trim();
        var entries = await services.Library.ListAsync();
        if (category is null || entries.FirstOrDefault(entry => string.Equals(entry.Directory, directory, StringComparison.OrdinalIgnoreCase))
            is not { } entry || string.Equals(entry.Category, category, StringComparison.Ordinal))
            return;
        var updated = entry with { Category = category };
        await services.Library.UpdateOrganizationAsync(updated);
        await ApplyGroupCategoryAsync(updated, category);
        UpdateLibrary(await ListLibraryAsync(), directory);
    }
}

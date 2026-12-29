using CommunityToolkit.Mvvm.Input;

using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.ViewModels.Gallery;

namespace AtomicArt.Desktop.ViewModels.Generation;

public sealed partial class GenerationChatViewModel
{
    [RelayCommand(CanExecute = nameof(CanReturn))]
    private Task ReturnToSourceAsync(CancellationToken ct)
    {
        GenerationItemViewModel? source = _active?.Group is { } group ? _gallery?.Items.FirstOrDefault(card =>
            GenerationChatIdentity.GetResponseId(card) == group.SourceCardId) : null;

        return source is null ? Task.CompletedTask : OpenAsync(source, ct);
    }

    [RelayCommand(CanExecute = nameof(CanOpenGroup))]
    private Task OpenGroupAsync(GenerationChatGroupViewModel? link, CancellationToken ct)
    {
        return link is null ? Task.CompletedTask
            : ExecuteAsync(token => OpenGroupSessionAsync(link.Group, token), nameof(OpenGroupAsync), ct);
    }

    private bool CanReturn()
    {
        return !IsLoading && CanReturnToSource;
    }

    private bool CanOpenGroup(GenerationChatGroupViewModel? link)
    {
        return !_isDisposed && !IsLoading && link is not null;
    }

    private async Task OpenGroupSessionAsync(GenerationChatGroup group, CancellationToken ct)
    {
        long version = ++_openVersion;

        if (_gallery is null || _panel is null)
        {
            return;
        }

        if (!_groups.TryGetValue(group.Id, out GenerationChatSessionViewModel? session))
        {
            GenerationItemViewModel? representative = _gallery.Items.FirstOrDefault(card => card.ChatGroup?.Id == group.Id);

            if (representative is null)
            {
                return;
            }

            session = _createSession();
            session.Connect(_gallery);

            try
            {
                await session.OpenGroupAsync(group, representative, ct);

                if (_isDisposed || version != _openVersion || !session.HasGroupVariants)
                {
                    session.Dispose();
                    return;
                }

                session.PropertyChanged += OnGroupChanged;
                _groups.Add(group.Id, session);
            }
            catch (Exception)
            {
                session.Dispose();
                throw;
            }
        }

        GenerationItemViewModel? source = _gallery.Items.FirstOrDefault(card => card.ChatGroup?.Id == group.Id) ?? session.Source;

        if (source is null)
        {
            return;
        }

        GenerationPanelPreset preset = new(source.ModelId, null, source.AspectRatio, source.Resolution,
            source.RequestSettings, References: null);

        if (await _panel.TryApplyPresetAsync(preset, ct) && !_isDisposed && version == _openVersion && session.HasGroupVariants)
        {
            Activate(session);
            IsExpanded = true;
        }
    }

    private void RefreshGroupLinks()
    {
        if (_active is null || _gallery is null || _active.Messages.Count == 0 || _active.IsGroup
            || _active.Source is not { } source)
        {
            return;
        }

        Guid conversationId = GenerationChatIdentity.GetConversationId(source);
        Guid sourceId = GenerationChatIdentity.GetResponseId(source);
        Dictionary<Guid, GenerationChatMessageViewModel> targets = [];

        foreach (GenerationChatMessageViewModel message in _active.Messages)
        {
            if (message.IsAssistant && message.HistoryResponseId is Guid id
                && (id == sourceId || message.ConversationId == conversationId))
            {
                targets[id] = message;
            }
        }

        if (targets.Count == 0)
        {
            return;
        }

        List<GenerationChatGroupViewModel> links = [];

        foreach (IGrouping<Guid, GenerationItemViewModel> cards in _gallery.Items
            .Where(card => card.ChatGroup is { } group && targets.ContainsKey(group.SourceCardId)
                && !_groups.ContainsKey(group.Id))
            .GroupBy(card => card.ChatGroup?.Id ?? Guid.Empty))
        {
            if (cards.MinBy(card => card.CreatedAtUtc) is { ChatGroup: { } group } first)
            {
                links.Add(new GenerationChatGroupViewModel(group, first.Prompt,
                    cards.Select(GenerationChatIdentity.GetResponseId).Distinct().Count(), _formatter));
            }
        }

        foreach (GenerationChatSessionViewModel session in _groups.Values)
        {
            if (session.Group is { } group && targets.ContainsKey(group.SourceCardId) && session.HasGroupVariants)
            {
                links.Add(new GenerationChatGroupViewModel(group, session.RepeatPrompt ?? string.Empty,
                    session.VariantCount, _formatter));
            }
        }

        ILookup<Guid, GenerationChatGroupViewModel> bySource = links.OrderBy(link => link.Group.CreatedAtUtc)
            .ThenBy(link => link.Group.Id).ToLookup(link => link.Group.SourceCardId);

        foreach ((Guid id, GenerationChatMessageViewModel target) in targets)
        {
            if (target.HasGroups || bySource.Contains(id))
            {
                target.SetGroups(bySource[id].ToArray());
            }
        }
    }

    private void OnGroupChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GenerationChatSessionViewModel.HasGroupVariants))
        {
            RefreshGroupLinks();
        }
    }

    private void OnGroupLabelsChanged(object? sender, EventArgs e)
    {
        RefreshGroupLinks();
    }
}

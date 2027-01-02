namespace FixFinder.Presentation;

/// <summary>
/// One box that narrows a list by something its rows say, as their impact or their status. It offers only what the rows do say, and is worth
/// showing only when that is more than one thing.
/// </summary>
/// <param name="everything">What the box says while it narrows nothing, as "All impacts".</param>
/// <param name="saidBy">What a row says that the box chooses by.</param>
/// <param name="narrowed">Lists the rows again, as another choice was made.</param>
public sealed class RowFilter<TRow>(string everything, Func<TRow, string> saidBy, Action narrowed) : Observable
{
    private string _chosen = everything;
    private bool _isFilling;

    public IReadOnlyList<string> Choices { get; private set; } = [everything];

    public string Chosen
    {
        get => _chosen;
        set
        {
            // The box lets go of its choice while it is given others, which is not the person choosing nothing.
            if (!_isFilling && value is not null && Set(ref _chosen, value)) narrowed();
        }
    }

    public bool IsUseful => Choices.Count > 2;

    public bool IsNarrowing => _chosen != everything;

    public bool Lists(TRow row) => !IsNarrowing || saidBy(row) == _chosen;

    /// <summary>Offers what these rows say, in the order they first say it, and keeps the choice made where one of them still says it.</summary>
    public void Offer(IEnumerable<TRow> rows)
    {
        List<string> choices = [everything, .. rows.Select(saidBy).Distinct()];
        if (!choices.Contains(_chosen)) _chosen = everything;
        if (choices.SequenceEqual(Choices)) return;

        _isFilling = true;
        Choices = choices;
        AllChanged();
        _isFilling = false;
        Changed(nameof(Chosen));
    }

    public void ListEverything()
    {
        _chosen = everything;
        Changed(nameof(Chosen));
    }
}

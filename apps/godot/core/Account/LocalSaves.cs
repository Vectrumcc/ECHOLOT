using System.Text.Json;
using System.Text.Json.Nodes;
using Echolot.Core.Story;

namespace Echolot.Core.Account;

/// <summary>
/// The saves of one account on this computer, and next to them a note: on which version of the service each of them builds, and whether
/// something has not been uploaded yet. Both are written at once, so neither a crash nor a missing connection loses anything.
/// </summary>
/// <remarks>
/// The game writes, the thread of <see cref="PlayerAccount"/> uploads: everything here is guarded by one lock. What counts is the state in
/// memory. If the disk is full, the upload still gets the newest one.
/// </remarks>
internal sealed class LocalSaves
{
    public const string NoteKey = "echolot.sync.v1", AsideKey = "echolot.earlier.v1";
    private const int MostAside = 20;

    /// <summary>What the note says about one slot.</summary>
    /// <param name="Base">Version of the service this state is or builds on. Null = the service had none.</param>
    /// <param name="Open">Version this state gets when it is uploaded. Null = it is uploaded.</param>
    /// <param name="Sent">Version that is or was on its way. If the service has it, only the answer was lost.</param>
    /// <param name="PlayedAt">ms since 1970.</param>
    /// <param name="OwnClock">Taken from the clock of this computer, without knowing how wrong it is.</param>
    /// <param name="Empty">The player has none any more. Otherwise a missing file is a damaged one.</param>
    /// <param name="Keep">What happens to the state this one replaces, see <see cref="LoginApi.Put"/>.</param>
    internal sealed record Note(Guid? Base = null, Guid? Open = null, Guid? Sent = null, long PlayedAt = 0, bool OwnClock = false, bool Empty = true, string? Keep = null);

    private readonly string _folder;
    private readonly FileStorage _files;
    private readonly Lock _gate = new();
    private readonly string?[] _texts = new string?[SaveSlots.All.Count];
    private readonly Note[] _notes = new Note[SaveSlots.All.Count];
    /// <summary>The file has the state in memory.</summary>
    private readonly bool[] _written = new bool[SaveSlots.All.Count];
    /// <summary>States that lost, or that a new journey replaced before they were uploaded: they still have to go to the earlier saves.</summary>
    private readonly List<(SaveSlot Slot, ServerSave Save)> _aside = [];
    /// <summary>Everything in memory is on the disk too.</summary>
    private bool _noteWritten = true;

    public LocalSaves(string folder)
    {
        _folder = folder;
        _files = new FileStorage(folder, secret: true);
        Load();
    }

    /// <summary>A file could not be written. The game goes on, but the player should know.</summary>
    public Action<Exception>? Failed { get; init; }

    /// <summary>Reads everything again: another game on this computer may have played meanwhile. After a full disk the memory knows more.</summary>
    public void Load()
    {
        lock (_gate)
        {
            if (!_noteWritten) return;
            JsonObject? note = null;
            try
            {
                note = JsonNode.Parse(_files.Get(NoteKey) ?? "null", documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject;
            }
            catch (JsonException)
            {
                // As without a note.
            }
            LoadAside();
            foreach (var slot in SaveSlots.All)
            {
                var text = _files.Get(slot.Key);
                var usable = SaveSlots.Parse(slot, text) is not null;
                _texts[slot.Index] = usable ? text : null;
                _written[slot.Index] = usable || text is null;
                _notes[slot.Index] = note?[slot.Name] is JsonObject o ? ReadNote(o)
                    // Nobody knows where this comes from and how old it is: whatever the service has counts more, but it is not thrown away.
                    : usable ? new Note(Open: Guid.NewGuid(), Empty: false) : new Note();
            }
        }
    }

    public string? Text(SaveSlot slot)
    {
        lock (_gate) return _texts[slot.Index];
    }

    public (string? Text, Note Note) Read(SaveSlot slot)
    {
        lock (_gate) return (_texts[slot.Index], _notes[slot.Index]);
    }

    public bool AnythingOpen
    {
        get
        {
            lock (_gate) return _aside.Count > 0 || _notes.Any(n => n.Open is not null);
        }
    }

    /// <summary>The game has saved, or removed its save.</summary>
    /// <exception cref="IOException">Disk full. What was given counts all the same, until the program ends.</exception>
    /// <returns>False if nothing has changed.</returns>
    public bool Write(SaveSlot slot, string? text, long playedAt, bool ownClock)
    {
        if (text is not null && slot != SaveSlots.Journey) text = SaveSlots.Tidy(slot, text, playedAt);
        lock (_gate)
        {
            var note = _notes[slot.Index];
            if (_texts[slot.Index] == text && note.Empty == text is null) return false;
            if (text is null && note.Open is { } open && _texts[slot.Index] is { } old) Aside(slot, new ServerSave(open, note.PlayedAt, old));
            // Only a new journey removes the old one.
            var keep = text is null ? "new" : note.Open is null ? null : note.Keep;
            Change(slot, text, note with { Open = Guid.NewGuid(), PlayedAt = playedAt, OwnClock = ownClock, Empty = text is null, Keep = keep }, tell: false);
            return true;
        }
    }

    /// <summary>This state wins over the one of the service, which then goes to the earlier saves.</summary>
    public void Win(SaveSlot slot, Guid? on, string? keep = "aside")
    {
        lock (_gate)
        {
            var note = _notes[slot.Index];
            Change(slot, _texts[slot.Index], note with { Base = on, Open = note.Open ?? Guid.NewGuid(), Sent = null, Keep = keep });
        }
    }

    /// <summary>Something else lies on the service, and both are put together.</summary>
    /// <param name="with">Makes one text of what is here.</param>
    public void Combine(SaveSlot slot, Guid? on, Func<string?, string?> with)
    {
        lock (_gate)
        {
            var text = with(_texts[slot.Index]);
            Change(slot, text, _notes[slot.Index] with { Base = on, Open = Guid.NewGuid(), Sent = null, Empty = text is null });
        }
    }

    /// <summary>Corrects a time from the clock of this computer as soon as the right one is known.</summary>
    public void Correct(SaveSlot slot, long offset, long now)
    {
        lock (_gate)
        {
            var note = _notes[slot.Index];
            if (note.Open is null || !note.OwnClock) return;
            var text = _texts[slot.Index];
            if (text is not null && slot != SaveSlots.Journey) text = SaveSlots.Correct(slot, text, offset, now);
            Change(slot, text, note with { PlayedAt = Math.Clamp(note.PlayedAt + offset, 0, now), OwnClock = false });
        }
    }

    /// <summary>A state from the service, or one that was put together of several.</summary>
    /// <param name="open">It still has to be uploaded.</param>
    public void Take(SaveSlot slot, string? text, Guid? version, long playedAt, bool open = false)
    {
        lock (_gate) Change(slot, text, new Note(version, open ? Guid.NewGuid() : null, null, playedAt, false, text is null));
    }

    /// <summary>What has to be uploaded, or null. From now on it counts as sent.</summary>
    public (ServerSave Save, Guid? On, string? Keep)? Send(SaveSlot slot)
    {
        lock (_gate)
        {
            var note = _notes[slot.Index];
            if (note.Open is not { } version) return null;
            if (note.Sent != version) Change(slot, _texts[slot.Index], note with { Sent = version });
            return (new ServerSave(version, note.PlayedAt, _texts[slot.Index]), note.Base, note.Keep);
        }
    }

    /// <summary>The service has this version. The game may have saved again since it was sent.</summary>
    public void Stored(SaveSlot slot, Guid version)
    {
        lock (_gate)
        {
            var note = _notes[slot.Index];
            var newest = note.Open == version;
            Change(slot, _texts[slot.Index], note with { Base = version, Sent = null, Open = newest ? null : note.Open, Keep = null });
        }
    }

    /// <summary>Removes everything of this account from this computer.</summary>
    public void Delete()
    {
        lock (_gate)
        {
            foreach (var slot in SaveSlots.All) (_texts[slot.Index], _notes[slot.Index]) = (null, new Note());
            _aside.Clear();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
    }

    /// <summary>
    /// An open state: first the note, then the text. After a crash between the two an old state is uploaded once more, but no new one is
    /// forgotten. The other way round, the note never says "uploaded" about a file that is older than that.
    /// </summary>
    private void Change(SaveSlot slot, string? text, Note note, bool tell = true)
    {
        if (_texts[slot.Index] != text) _written[slot.Index] = false;
        (_texts[slot.Index], _notes[slot.Index]) = (text, note);
        _noteWritten = false;
        try
        {
            WriteTexts(open: false);
            _files.Set(NoteKey, new JsonObject(SaveSlots.All.Select(s => KeyValuePair.Create(s.Name, (JsonNode?)WriteNote(_notes[s.Index])))) { ["v"] = 1 }.ToJsonString());
            WriteTexts(open: true);
            _noteWritten = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!tell) throw;
            Failed?.Invoke(e);
        }
    }

    /// <summary>Also those that failed the last time.</summary>
    private void WriteTexts(bool open)
    {
        foreach (var slot in SaveSlots.All)
        {
            if (_written[slot.Index] || (_notes[slot.Index].Open is not null) != open) continue;
            if (_texts[slot.Index] is { } text) _files.Set(slot.Key, text);
            else _files.Remove(slot.Key);
            _written[slot.Index] = true;
        }
    }

    // ---------- For the earlier saves ----------

    public void Aside(SaveSlot slot, ServerSave save)
    {
        lock (_gate)
        {
            if (slot == SaveSlots.Crews || _aside.Exists(a => a.Slot == slot && a.Save.Version == save.Version)) return;
            _aside.Add((slot, save));
            if (_aside.Count > MostAside) _aside.RemoveAt(0);
            StoreAside();
        }
    }

    /// <summary>The next one the service still has to get, or null.</summary>
    public (SaveSlot Slot, ServerSave Save)? NextAside()
    {
        lock (_gate) return _aside.Count > 0 ? _aside[0] : null;
    }

    public void AsideDone(Guid version)
    {
        lock (_gate)
        {
            _aside.RemoveAll(a => a.Save.Version == version);
            StoreAside();
        }
    }

    private void StoreAside()
    {
        try
        {
            if (_aside.Count == 0) _files.Remove(AsideKey);
            else _files.Set(AsideKey, new JsonArray([.. _aside.Select(a => new JsonObject { ["slot"] = a.Slot.Name, ["version"] = a.Save.Version.ToString(), ["played_at"] = a.Save.PlayedAt, ["data"] = a.Save.Data })]).ToJsonString());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Failed?.Invoke(e);
        }
    }

    private void LoadAside()
    {
        _aside.Clear();
        try
        {
            if (JsonNode.Parse(_files.Get(AsideKey) ?? "null", documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) is not JsonArray all) return;
            foreach (var o in all.OfType<JsonObject>())
            {
                var slot = SaveSlots.All.FirstOrDefault(s => s.Name == o["slot"].Text());
                var data = o["data"].Text();
                if (slot is null || !Guid.TryParseExact(o["version"].Text(), "D", out var version) || SaveSlots.Parse(slot, data) is null) continue;
                _aside.Add((slot, new ServerSave(version, (long)Math.Clamp(o["played_at"].Number() ?? 0, 0, 4e12), data)));
            }
        }
        catch (JsonException)
        {
            // Damaged: these states had lost anyway.
        }
    }

    private static JsonObject WriteNote(Note n) => new()
    {
        ["version"] = n.Base?.ToString(), ["open"] = n.Open?.ToString(), ["sent"] = n.Sent?.ToString(), ["played_at"] = n.PlayedAt, ["own_clock"] = n.OwnClock, ["empty"] = n.Empty, ["keep"] = n.Keep,
    };

    private static Note ReadNote(JsonObject o)
    {
        Guid? Version(string name) => Guid.TryParseExact(o[name].Text(), "D", out var id) ? id : null;
        var keep = o["keep"].Text();
        return new Note(Version("version"), Version("open"), Version("sent"), (long)Math.Clamp(o["played_at"].Number() ?? 0, 0, 4e12), o["own_clock"].Flag(), o["empty"].Flag(), keep is "new" or "aside" ? keep : null);
    }
}

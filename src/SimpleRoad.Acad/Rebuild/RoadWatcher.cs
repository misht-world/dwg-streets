using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Core.Application;

namespace SimpleRoad.Acad.Rebuild;

/// <summary>
/// «Живая» модель (SPEC v2 §5): правка, копия или стирание оси (основной или оси элемента) → id в очередь «грязных»; перестроение — после команды
/// (CommandEnded) или в простое (правки из палитры свойств без команды). Во время команды и drag ничего не считается.
/// После U / UNDO / REDO очередь сбрасывается: отмена сама восстанавливает и ось, и блок.
/// </summary>
internal static class RoadWatcher
{
    private static readonly HashSet<string> UndoCommands = new(StringComparer.OrdinalIgnoreCase) { "U", "UNDO", "REDO", "MREDO", "OOPS" };
    private static readonly Dictionary<Database, Queue> Queues = new();
    private static int _paused;
    private static bool _undoInProgress;

    public static void Attach()
    {
        foreach (Document doc in AcApp.DocumentManager)
        {
            Attach(doc);
        }

        AcApp.DocumentManager.DocumentCreated += (_, e) => Attach(e.Document);
        AcApp.DocumentManager.DocumentToBeDestroyed += (_, e) => Queues.Remove(e.Document.Database);
        Autodesk.AutoCAD.ApplicationServices.Application.Idle += OnIdle;
    }

    /// <summary>
    /// Отложить действие до конца текущей команды (или до простоя): так правка ручкой записывается
    /// одним пересчётом после отпускания, а не во время drag.
    /// </summary>
    public static void Defer(Database db, Action<Document> action)
    {
        if (Queues.TryGetValue(db, out var q))
        {
            q.Deferred.Add(action);
        }
    }

    /// <summary>Приостановить наблюдение на время собственных изменений плагина.</summary>
    public static IDisposable Pause() => new PauseScope();

    private static void Attach(Document doc)
    {
        if (Queues.ContainsKey(doc.Database))
        {
            return;
        }

        Queues[doc.Database] = new Queue();
        doc.Database.ObjectModified += OnObjectModified;
        doc.Database.ObjectErased += OnObjectErased;
        doc.Database.ObjectAppended += OnObjectAppended;
        doc.CommandWillStart += (_, e) => _undoInProgress = UndoCommands.Contains(e.GlobalCommandName);
        doc.CommandEnded += (_, e) => OnCommandFinished(doc, e.GlobalCommandName);
        doc.CommandCancelled += (_, e) => OnCommandFinished(doc, e.GlobalCommandName);
    }

    private static void OnObjectModified(object? sender, ObjectEventArgs e)
    {
        if (_paused > 0 || _undoInProgress || e.DBObject is not Polyline pl || !IsTracked(pl))
        {
            return;
        }

        if (sender is Database db && Queues.TryGetValue(db, out var q))
        {
            q.Modified.Add(pl.ObjectId);
        }
    }

    /// <summary>
    /// Новая полилиния (COPY, MIRROR с копией, вставка из буфера). Словарь расширений при клонировании
    /// может появиться позже события, поэтому в очередь идут все полилинии; лишние отсеются при чтении модели.
    /// </summary>
    private static void OnObjectAppended(object? sender, ObjectEventArgs e)
    {
        if (_paused > 0 || _undoInProgress || e.DBObject is not Polyline pl)
        {
            return;
        }

        if (sender is Database db && Queues.TryGetValue(db, out var q))
        {
            q.Modified.Add(pl.ObjectId);
        }
    }

    private static void OnObjectErased(object? sender, ObjectErasedEventArgs e)
    {
        if (_paused > 0 || _undoInProgress || e.DBObject is not Polyline pl || !IsTracked(pl))
        {
            return;
        }

        if (sender is Database db && Queues.TryGetValue(db, out var q))
        {
            (e.Erased ? q.Erased : q.Modified).Add(pl.ObjectId);
        }
    }

    /// <summary>Основная ось (модель в словаре расширений), ось элемента или граница въездов (метки XData).</summary>
    private static bool IsTracked(Polyline pl) => !pl.ExtensionDictionary.IsNull || AxisTag.Read(pl) is not null || BoundaryTag.Read(pl).Count > 0;

    private static void OnCommandFinished(Document doc, string command)
    {
        _undoInProgress = false;
        if (!Queues.TryGetValue(doc.Database, out var q))
        {
            return;
        }

        if (UndoCommands.Contains(command))
        {
            q.Clear();
            Commands.PaletteCommands.Refresh(doc);
            return;
        }

        if (q.IsEmpty)
        {
            return;
        }

        using (doc.LockDocument())
        {
            Process(doc, q);
        }

        Commands.PaletteCommands.Refresh(doc);
    }

    private static void OnIdle(object? sender, EventArgs e)
    {
        var doc = AcApp.DocumentManager.MdiActiveDocument;
        if (doc is null || !string.IsNullOrEmpty(doc.CommandInProgress)
            || !Queues.TryGetValue(doc.Database, out var q) || q.IsEmpty)
        {
            return;
        }

        using (doc.LockDocument())
        {
            Process(doc, q);
        }

        Commands.PaletteCommands.Refresh(doc);
    }

    private static void Process(Document doc, Queue q)
    {
        if (q.IsEmpty)
        {
            return;
        }

        var erased = q.Erased.ToList();
        var modified = q.Modified.Except(erased).ToList();
        var deferred = q.Deferred.ToList();
        q.Clear();
        try
        {
            foreach (var action in deferred)
            {
                action(doc);
            }

            if (erased.Count > 0)
            {
                RoadService.RemoveOutputs(doc, erased);
            }

            if (modified.Count > 0)
            {
                RoadService.Rebuild(doc, modified);
            }
        }
        catch (Exception ex)
        {
            doc.Editor.WriteMessage($"\nSimple Road: ошибка перестроения: {ex.Message}");
        }
    }

    private sealed class Queue
    {
        public HashSet<ObjectId> Modified { get; } = new();

        public HashSet<ObjectId> Erased { get; } = new();

        public List<Action<Document>> Deferred { get; } = new();

        public bool IsEmpty => Modified.Count == 0 && Erased.Count == 0 && Deferred.Count == 0;

        public void Clear()
        {
            Modified.Clear();
            Erased.Clear();
            Deferred.Clear();
        }
    }

    private sealed class PauseScope : IDisposable
    {
        private bool _disposed;

        public PauseScope() => _paused++;

        public void Dispose()
        {
            if (!_disposed)
            {
                _paused--;
                _disposed = true;
            }
        }
    }
}

namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// A failure an action reports in its own words when it is not an Azure DevOps error (the browser would not
/// open). <see cref="ActionPipeline"/> shows <see cref="Exception.Message"/>, so it must be safe to show.
/// </summary>
public sealed class ActionFailedException : Exception
{
    public ActionFailedException()
    {
    }

    public ActionFailedException(string message)
        : base(message)
    {
    }

    public ActionFailedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// Whether earlier requests of the action were already sent before this one failed (a rerun of several stages):
    /// the log says "failed part-way". False for an action of one request whose failure is said in words.
    /// </summary>
    public bool PartWay { get; init; }

    /// <summary>
    /// Whether what failed came before the action's own write (an image's upload): the refusal says nothing about the scope
    /// that write needs.
    /// </summary>
    public bool IsBeforeWrite { get; init; }

    /// <summary>
    /// Whether <see cref="ActionPipeline"/> runs the action's refresh after this failure too: it is not known whether the
    /// write was carried out, so the lists are read again at once.
    /// </summary>
    public bool ReadAgain { get; init; }
}

/// <summary>
/// A direct action that found its work already done (Like on a comment already liked, Azure DevOps answering 409): the
/// toast says so in these words, with no Undo, since there is nothing of this action to undo. <see cref="Exception.Message"/>
/// is shown, so it must be safe to show.
/// </summary>
public sealed class ActionAlreadyDoneException : Exception
{
    public ActionAlreadyDoneException()
    {
    }

    public ActionAlreadyDoneException(string message)
        : base(message)
    {
    }

    public ActionAlreadyDoneException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown by an action's send before it sent anything, when what it read just before shows that the request the dialog
/// showed is no longer the one to send (Flag found me a reviewer already: the PUT shown would reset my vote). Nothing is
/// sent in its place, since what is sent is only ever what was shown: the toast says so in these words (what to do
/// instead), the log says "not sent", and the data is read again. <see cref="Exception.Message"/> is shown, so it must be
/// safe to show.
/// </summary>
public sealed class ActionNotSentException : Exception
{
    public ActionNotSentException()
    {
    }

    public ActionNotSentException(string message)
        : base(message)
    {
    }

    public ActionNotSentException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown by a direct action's send when the request was sent and accepted, but its answer does not let the app offer the
/// way back (no new revision in it, a status other than the one sent): the toast says so in these words, the data is read
/// again, and no Undo is offered. <see cref="Exception.Message"/> is shown, so it must be safe to show.
/// </summary>
public sealed class ActionDoneWithoutUndoException : Exception
{
    public ActionDoneWithoutUndoException()
    {
    }

    public ActionDoneWithoutUndoException(string message)
        : base(message)
    {
    }

    public ActionDoneWithoutUndoException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

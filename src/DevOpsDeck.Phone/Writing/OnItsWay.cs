namespace DevOpsDeck.Phone.Writing;

/// <summary>A write that has not ended: what to say of it to a person who wants to go to another project.</summary>
/// <param name="Write">The one time it is sent: the same words can be of another one.</param>
/// <param name="Now">That it is on its way, as a sentence: why they have to wait.</param>
/// <param name="IfLeft">What is known of it when they go all the same.</param>
internal sealed record OnItsWay(object Write, string Now, string IfLeft);

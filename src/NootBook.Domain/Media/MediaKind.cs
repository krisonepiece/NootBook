namespace NootBook.Domain.Media;

/// <summary>How a notebook source is organized.</summary>
public enum MediaKind
{
    /// <summary>A single film.</summary>
    Movie,

    /// <summary>An episode of a series (season/episode optional).</summary>
    Series,

    /// <summary>A standalone video.</summary>
    Video,

    /// <summary>A course unit.</summary>
    Course,

    /// <summary>Lines curated from several sources.</summary>
    Mixed,
}

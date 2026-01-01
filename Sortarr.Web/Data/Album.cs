// --------------------------------------------------------------
// Copyright (c) Societe Generale. All rights reserved.
// --------------------------------------------------------------

namespace Sortarr.Web.Data;

public class Album
{
    public int Id { get; set; }
    /// <summary>
    /// Path on disk
    /// </summary>
    public string Path { get; set; }

    /// <summary>
    /// Created by the user, not automatically created
    /// </summary>
    public bool UserCreated { get; set; }

    public string Name { get; set; }

    public string? Description { get; set; }
}
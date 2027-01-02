// This fork keeps the original's version number and adds a revision of its own,
// such as 3.0.0-home.3. Raise the revision for every build you install. After
// merging a new original version, start again at 1. See FORK.md.
static partial class Recorder {
    const int HomeRevision=1;
    static string HomeVersion {get{return Release+"-home."+HomeRevision;}}
}

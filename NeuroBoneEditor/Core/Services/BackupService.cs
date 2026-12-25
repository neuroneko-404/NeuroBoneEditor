namespace NeuroBoneEditor.Core.Services;

/// <summary>Makes a copy of the settings folder when the plugin starts.</summary>
public sealed class BackupService(MainLogger log, FilenameService provider) : BaseBackupService<FilenameService>(log, provider);
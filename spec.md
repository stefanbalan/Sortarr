# Sortarr

## Purpose

The purpose of this project is to provide a web application that allows users to sort and manage their collections of photos and videos (primarely). It is built using ASP.NET Core and Entity Framework Core, with a focus on providing a user-friendly interface and efficient data management capabilities.

## Where?

Ideally will run in a docker on my NAS and data mounted in such a way that it allows hradlinks to be created for the media files instead of physically moving the files. The database will be a SQLite and the application will be accessible via a web browser.

Q: Can the long processing tasks of indexing the media files be done in the same process as the backend or is it necessary to have a separate process so that the web application remains responsive?

## How?

A folder is defined as the root of the collection and all media files will be hardlinked (if possible) to a new folder structure that is based on the metadata of the media files.

The operation of adding media files to the collection:
- the user provides a path to be be indexed, the path is transformed to a relative path based on the root of the collection and stored in the database
- for each media file in the path, the metadata is extracted and stored in the database: original filename and path, creation date (in order of priority: file creation date, overriden by date from filename - a few formats will be defined in the configuration- overriden by date from metadata if available - EXIF, any metadata available for video files? ), file size, file type (image, video, audio), and any other relevant metadata that can be extracted from the media file
- the database is searched for any existing media files that have the same filesize; if any are found, the hash of the new file is computed and compared with the hashes of the existing files (either stored in the database or computed on the fly) to determine if the new file is a duplicate; if it is a duplicate, it is not added to the collection and the user is notified; if it is not a duplicate, it is added to the collection and hardlinked to the new folder structure based on its metadata
- the destination inside the library for the new file is determined by a flag in the request that indicates whether the source is already organized as albums or not; for albums, the destination is determined by the album name (the last level of the path) and the original filename; for non-albums, the destination folder is the creation date of the file in the format YYYY-MM and the filename is the original filename; if the destination folder does not exist, it is created; if a file with the same name already exists in the destination folder, a suffix is added to the filename to make it unique (e.g. "filename (1).jpg", "filename (2).jpg", etc.)
- An important operation is rescanning the collection to ensure that the database is in sync with the actual files on disk. This operation will check for any new files that have been added to the collection folder, as well as any files that have been removed or renamed. If any discrepancies are found, the database will be updated accordingly and the changes will be logged to a history table 
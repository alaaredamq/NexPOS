import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';

/// A file the person picked on the phone.
class PickedFile {
  PickedFile(this.name, this.bytes);
  final String name;
  final Uint8List bytes;
}

/// The phone's own file windows. Tests replace the two functions.
class Files {
  /// Lets the person pick a file with one of these [extensions]; null when they close the window.
  static Future<PickedFile?> Function(List<String> extensions) pick = _pick;

  /// Lets the person choose where to keep a file; false when they close the window.
  static Future<bool> Function(String name, Uint8List bytes, String mimeType) save = _save;

  static Future<PickedFile?> _pick(List<String> extensions) async {
    final file = await FilePicker.pickFile(type: FileType.custom, allowedExtensions: extensions);
    return file == null ? null : PickedFile(file.name, await file.readAsBytes());
  }

  static Future<bool> _save(String name, Uint8List bytes, String mimeType) async =>
      await FilePicker.saveFile(fileName: name, bytes: bytes, mimeType: mimeType) != null;
}

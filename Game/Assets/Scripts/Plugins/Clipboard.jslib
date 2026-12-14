// Tiny JavaScript helper for the WebGL build: Unity's own clipboard
// (GUIUtility.systemCopyBuffer) doesn't reach the real browser clipboard.
mergeInto(LibraryManager.library, {
  DKC_CopyToClipboard: function (textPtr) {
    var text = UTF8ToString(textPtr);
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).catch(function () {});
    }
  }
});

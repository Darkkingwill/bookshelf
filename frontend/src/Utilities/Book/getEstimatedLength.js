import _ from 'lodash';

function format(seconds) {
  const minutes = Math.round(seconds / 60);

  return `${Math.floor(minutes / 60)}h ${String(minutes % 60).padStart(2, '0')}m`;
}

// The length of a book is that of one recording: the main one, or the first other one when there is no main one. A book
// can also have a main recording for each of its editions; the first edition counts then.
function getOneRecording(bookFiles) {
  const [first] = _.sortBy(bookFiles, [(file) => file.recording ?? '', 'editionId']);

  return bookFiles.filter((file) => file.editionId === first.editionId && file.recording === first.recording);
}

// A file whose length has not been read yet still reports its bitrate ("123 kbps"), so length is size / bitrate. It is
// within a few percent for the constant-bitrate AAC files this library holds.
export default function getEstimatedLength(bookFiles) {
  const files = getOneRecording(bookFiles || []);

  if (files.length && files.every((file) => file.duration > 0)) {
    return format(files.reduce((total, file) => total + file.duration, 0));
  }

  const seconds = files.reduce((total, file) => {
    const kbps = parseInt(file.mediaInfo && file.mediaInfo.audioBitRate);

    return kbps > 0 ? total + (file.size * 8) / (kbps * 1000) : total;
  }, 0);

  return seconds ? `~${format(seconds)}` : '';
}

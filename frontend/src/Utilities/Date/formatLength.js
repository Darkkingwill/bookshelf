// Length of an audiobook, "15 h 41 min"
function formatLength(seconds) {
  if (!seconds || seconds <= 0) {
    return '';
  }

  const minutes = Math.floor(seconds / 60);
  const hours = Math.floor(minutes / 60);

  return hours > 0 ? `${hours} h ${minutes % 60} min` : `${Math.max(1, minutes)} min`;
}

export default formatLength;

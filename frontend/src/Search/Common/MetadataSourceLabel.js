import PropTypes from 'prop-types';
import React from 'react';
import Label from 'Components/Label';
import { kinds, sizes } from 'Helpers/Props';
import translate from 'Utilities/String/translate';

const sourceNames = {
  audible: 'Audible',
  googlebooks: 'Google Books',
  hardcover: 'Hardcover',
  openlibrary: 'Open Library'
};

// Ids from a metadata provider carry its key ("hardcover:123"), Goodreads ids are bare numbers.
function getSourceName(foreignId) {
  const separatorIndex = foreignId.indexOf(':');

  if (separatorIndex === -1) {
    return 'Goodreads';
  }

  const key = foreignId.substring(0, separatorIndex);

  return sourceNames[key] || key;
}

function MetadataSourceLabel({ foreignId }) {
  return (
    <Label
      kind={kinds.INFO}
      size={sizes.LARGE}
    >
      {translate('Source')}: {getSourceName(foreignId)}
    </Label>
  );
}

MetadataSourceLabel.propTypes = {
  foreignId: PropTypes.string.isRequired
};

export default MetadataSourceLabel;

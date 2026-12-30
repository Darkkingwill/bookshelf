import PropTypes from 'prop-types';
import React from 'react';
import formatLength from 'Utilities/Date/formatLength';
import formatBytes from 'Utilities/Number/formatBytes';
import translate from 'Utilities/String/translate';
import styles from './RecordingDescription.css';

// One recording of a book: who reads it, and how long, how good and how big it is
function RecordingDescription(props) {
  const {
    name,
    narrator,
    duration,
    quality,
    size
  } = props;

  const details = [
    formatLength(duration),
    quality?.quality?.name,
    size > 0 ? formatBytes(size) : null
  ].filter(Boolean);

  return (
    <div className={styles.recording}>
      {
        name ?
          <div className={styles.name}>
            {name}
          </div> :
          null
      }

      <div>
        {narrator ? translate('ReadByNarrator', { narrator }) : translate('UnknownNarrator')}
      </div>

      <div className={styles.details}>
        {details.join(' · ')}
      </div>
    </div>
  );
}

RecordingDescription.propTypes = {
  name: PropTypes.string,
  narrator: PropTypes.string,
  duration: PropTypes.number,
  quality: PropTypes.object,
  size: PropTypes.number
};

export default RecordingDescription;

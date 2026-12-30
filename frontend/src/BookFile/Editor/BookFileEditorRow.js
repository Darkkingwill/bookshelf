import PropTypes from 'prop-types';
import React from 'react';
import BookQuality from 'Book/BookQuality';
import RelativeDateCellConnector from 'Components/Table/Cells/RelativeDateCellConnector';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import TableSelectCell from 'Components/Table/Cells/TableSelectCell';
import TableRow from 'Components/Table/TableRow';
import formatLength from 'Utilities/Date/formatLength';
import formatBytes from 'Utilities/Number/formatBytes';
import BookFileActionsCell from './BookFileActionsCell';
import BookFileRecordingCell from './BookFileRecordingCell';
import styles from './BookFileEditorRow.css';

function BookFileEditorRow(props) {
  const {
    id,
    authorId,
    bookId,
    path,
    recording,
    narrator,
    duration,
    size,
    dateAdded,
    quality,
    qualityCutoffNotMet,
    isSelected,
    hasSeveralRecordings,
    onSelectedChange,
    deleteBookFile
  } = props;

  return (
    <TableRow>
      <TableSelectCell
        id={id}
        isSelected={isSelected}
        onSelectedChange={onSelectedChange}
      />
      <TableRowCell
        className={styles.path}
      >
        {path}
      </TableRowCell>

      <BookFileRecordingCell
        id={id}
        recording={recording}
        narrator={narrator}
        hasSeveralRecordings={hasSeveralRecordings}
      />

      <TableRowCell
        className={styles.duration}
      >
        {formatLength(duration)}
      </TableRowCell>

      <TableRowCell
        className={styles.size}
      >
        {formatBytes(size)}
      </TableRowCell>

      <RelativeDateCellConnector
        className={styles.dateAdded}
        date={dateAdded}
      />

      <TableRowCell
        className={styles.quality}
      >
        <BookQuality
          quality={quality}
          isCutoffNotMet={qualityCutoffNotMet}
        />
      </TableRowCell>

      <BookFileActionsCell
        id={id}
        authorId={authorId}
        bookId={bookId}
        path={path}
        deleteBookFile={deleteBookFile}
      />
    </TableRow>
  );
}

BookFileEditorRow.propTypes = {
  id: PropTypes.number.isRequired,
  authorId: PropTypes.number,
  bookId: PropTypes.number,
  path: PropTypes.string.isRequired,
  recording: PropTypes.string,
  narrator: PropTypes.string,
  duration: PropTypes.number,
  size: PropTypes.number.isRequired,
  quality: PropTypes.object.isRequired,
  qualityCutoffNotMet: PropTypes.bool.isRequired,
  dateAdded: PropTypes.string.isRequired,
  isSelected: PropTypes.bool,
  hasSeveralRecordings: PropTypes.bool.isRequired,
  onSelectedChange: PropTypes.func.isRequired,
  deleteBookFile: PropTypes.func.isRequired
};

export default BookFileEditorRow;

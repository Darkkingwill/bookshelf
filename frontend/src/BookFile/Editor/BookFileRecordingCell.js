import PropTypes from 'prop-types';
import React, { Component } from 'react';
import Link from 'Components/Link/Link';
import TableRowCell from 'Components/Table/Cells/TableRowCell';
import translate from 'Utilities/String/translate';
import EditRecordingModal from './EditRecordingModal';
import styles from './BookFileRecordingCell.css';

class BookFileRecordingCell extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      isEditModalOpen: false
    };
  }

  //
  // Listeners

  onEditPress = () => {
    this.setState({ isEditModalOpen: true });
  };

  onEditModalClose = () => {
    this.setState({ isEditModalOpen: false });
  };

  //
  // Render

  render() {
    const {
      id,
      recording,
      narrator,
      hasSeveralRecordings
    } = this.props;

    const name = recording || (hasSeveralRecordings ? translate('MainRecording') : null);

    return (
      <TableRowCell className={styles.recording}>
        <Link
          title={translate('ClickToEditRecording')}
          onPress={this.onEditPress}
        >
          {
            name ?
              <div className={styles.name}>
                {name}
              </div> :
              null
          }

          {
            narrator !== recording || !narrator ?
              <div className={narrator ? undefined : styles.unknown}>
                {narrator ? translate('ReadByNarrator', { narrator }) : translate('UnknownNarrator')}
              </div> :
              null
          }
        </Link>

        <EditRecordingModal
          isOpen={this.state.isEditModalOpen}
          id={id}
          onModalClose={this.onEditModalClose}
        />
      </TableRowCell>
    );
  }
}

BookFileRecordingCell.propTypes = {
  id: PropTypes.number.isRequired,
  recording: PropTypes.string,
  narrator: PropTypes.string,
  hasSeveralRecordings: PropTypes.bool.isRequired
};

export default BookFileRecordingCell;

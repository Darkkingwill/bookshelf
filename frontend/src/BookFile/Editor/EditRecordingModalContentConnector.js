import PropTypes from 'prop-types';
import React, { Component } from 'react';
import { connect } from 'react-redux';
import { createSelector } from 'reselect';
import { updateBookFiles } from 'Store/Actions/bookFileActions';
import EditRecordingModalContent from './EditRecordingModalContent';

function isSameRecording(a, b) {
  return a.bookId === b?.bookId && a.editionId === b.editionId && (a.recording ?? '') === (b.recording ?? '');
}

function createMapStateToProps() {
  return createSelector(
    (state) => state.bookFiles,
    (state, { id }) => id,
    (bookFiles, id) => {
      const bookFile = bookFiles.items.find((x) => x.id === id);

      return {
        // Every file of the recording, which can be split over many
        bookFileIds: bookFiles.items.filter((x) => isSameRecording(x, bookFile)).map((x) => x.id),
        otherNames: bookFiles.items
          .filter((x) => x.bookId === bookFile?.bookId && !isSameRecording(x, bookFile))
          .map((x) => x.recording ?? ''),
        narrator: bookFile?.narrator,
        recording: bookFile?.recording,
        isSaving: bookFiles.isSaving,
        saveError: bookFiles.saveError
      };
    }
  );
}

const mapDispatchToProps = {
  updateBookFiles
};

class EditRecordingModalContentConnector extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    this.state = {
      hasSubmitted: false
    };
  }

  componentDidUpdate(prevProps) {
    const {
      isSaving,
      saveError
    } = this.props;

    // Only close once the server has accepted the change, so a failure stays visible.
    if (this.state.hasSubmitted && prevProps.isSaving && !isSaving && !saveError) {
      this.props.onModalClose(true);
    }
  }

  //
  // Listeners

  onSavePress = ({ narrator, recording }) => {
    this.setState({ hasSubmitted: true });

    this.props.updateBookFiles({
      bookFileIds: this.props.bookFileIds,
      narrator,
      recording
    });
  };

  //
  // Render

  render() {
    const {
      narrator,
      recording,
      otherNames,
      isSaving,
      saveError,
      onModalClose
    } = this.props;

    return (
      <EditRecordingModalContent
        narrator={narrator}
        recording={recording}
        otherNames={otherNames}
        isSaving={isSaving}
        hasSaveError={this.state.hasSubmitted && !isSaving && !!saveError}
        onSavePress={this.onSavePress}
        onModalClose={onModalClose}
      />
    );
  }
}

EditRecordingModalContentConnector.propTypes = {
  id: PropTypes.number.isRequired,
  bookFileIds: PropTypes.arrayOf(PropTypes.number).isRequired,
  narrator: PropTypes.string,
  recording: PropTypes.string,
  otherNames: PropTypes.arrayOf(PropTypes.string).isRequired,
  isSaving: PropTypes.bool.isRequired,
  saveError: PropTypes.object,
  updateBookFiles: PropTypes.func.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default connect(createMapStateToProps, mapDispatchToProps)(EditRecordingModalContentConnector);

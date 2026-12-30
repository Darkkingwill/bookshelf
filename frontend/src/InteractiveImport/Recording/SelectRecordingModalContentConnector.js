import _ from 'lodash';
import PropTypes from 'prop-types';
import React, { Component } from 'react';
import { connect } from 'react-redux';
import { createSelector } from 'reselect';
import { updateInteractiveImportItems } from 'Store/Actions/interactiveImportActions';
import SelectRecordingModalContent from './SelectRecordingModalContent';

function getFolder(path) {
  return path.replace(/[\\/][^\\/]*$/, '');
}

// A copy can be many files, all with the narrator and the total length of the copy. Files the library already has
// can be in the list as well, even in the same folder; nothing is asked about those, so they are never part of it.
function isSameCopy(a, b) {
  return a.id === b.id || (
    !!a.existingRecordings?.length &&
    a.book?.id === b.book?.id &&
    a.narrator === b.narrator &&
    a.duration === b.duration &&
    (a.duration > 0 || getFolder(a.path) === getFolder(b.path))
  );
}

function createMapStateToProps() {
  return createSelector(
    (state) => state.interactiveImport.items,
    (state, { id }) => id,
    (items, id) => {
      const item = items.find((x) => x.id === id);
      const copy = items.filter((x) => isSameCopy(x, item));

      return {
        ids: copy.map((x) => x.id),
        bookTitle: item.book?.title ?? '',
        narrator: item.narrator,
        duration: item.duration,
        quality: item.quality,
        size: _.sumBy(copy, 'size'),
        recording: item.recording,
        recordingMode: item.recordingMode,
        existingRecordings: item.existingRecordings ?? []
      };
    }
  );
}

const mapDispatchToProps = {
  updateInteractiveImportItems
};

class SelectRecordingModalContentConnector extends Component {

  //
  // Control

  select(recordingMode, recording) {
    this.props.updateInteractiveImportItems({
      ids: this.props.ids,
      recording,
      recordingMode,
      needsRecordingChoice: false
    });

    this.props.onModalClose(true);
  }

  //
  // Listeners

  onReplace = (recording) => {
    this.select('replace', recording);
  };

  onKeepBoth = (recording) => {
    this.select('keepBoth', recording);
  };

  //
  // Render

  render() {
    return (
      <SelectRecordingModalContent
        {...this.props}
        onReplace={this.onReplace}
        onKeepBoth={this.onKeepBoth}
      />
    );
  }
}

SelectRecordingModalContentConnector.propTypes = {
  id: PropTypes.number.isRequired,
  ids: PropTypes.arrayOf(PropTypes.number).isRequired,
  updateInteractiveImportItems: PropTypes.func.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default connect(createMapStateToProps, mapDispatchToProps)(SelectRecordingModalContentConnector);

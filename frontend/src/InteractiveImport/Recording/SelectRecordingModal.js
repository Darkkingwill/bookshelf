import PropTypes from 'prop-types';
import React from 'react';
import Modal from 'Components/Modal/Modal';
import SelectRecordingModalContentConnector from './SelectRecordingModalContentConnector';

function SelectRecordingModal(props) {
  const {
    isOpen,
    onModalClose,
    ...otherProps
  } = props;

  return (
    <Modal
      isOpen={isOpen}
      onModalClose={onModalClose}
    >
      {
        isOpen ?
          <SelectRecordingModalContentConnector
            {...otherProps}
            onModalClose={onModalClose}
          /> :
          null
      }
    </Modal>
  );
}

SelectRecordingModal.propTypes = {
  isOpen: PropTypes.bool.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default SelectRecordingModal;

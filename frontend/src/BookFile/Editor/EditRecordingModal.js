import PropTypes from 'prop-types';
import React from 'react';
import Modal from 'Components/Modal/Modal';
import EditRecordingModalContentConnector from './EditRecordingModalContentConnector';

function EditRecordingModal(props) {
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
          <EditRecordingModalContentConnector
            {...otherProps}
            onModalClose={onModalClose}
          /> :
          null
      }
    </Modal>
  );
}

EditRecordingModal.propTypes = {
  isOpen: PropTypes.bool.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default EditRecordingModal;

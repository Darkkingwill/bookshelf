import PropTypes from 'prop-types';
import React from 'react';
import Alert from 'Components/Alert';
import Button from 'Components/Link/Button';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { kinds } from 'Helpers/Props';
import RecordingDescription from 'InteractiveImport/Recording/RecordingDescription';
import translate from 'Utilities/String/translate';
import styles from './ConfirmImportModalContent.css';

function ConfirmImportModalContent(props) {
  const {
    replacedRecordings,
    onConfirmImportPress,
    onModalClose
  } = props;

  return (
    <ModalContent onModalClose={onModalClose}>
      <ModalHeader>
        {translate('ReplaceRecordings')}
      </ModalHeader>

      <ModalBody>
        <Alert>
          {translate('ReplaceRecordingsMessageText')}
        </Alert>

        {
          replacedRecordings.map(({ key, bookTitle, recording }) => {
            return (
              <div
                key={key}
                className={styles.book}
              >
                <b>{bookTitle}</b>

                <RecordingDescription {...recording} />
              </div>
            );
          })
        }
      </ModalBody>

      <ModalFooter>
        <Button onPress={onModalClose}>
          {translate('Cancel')}
        </Button>

        <Button
          kind={kinds.DANGER}
          onPress={onConfirmImportPress}
        >
          {translate('Replace')}
        </Button>
      </ModalFooter>
    </ModalContent>
  );
}

ConfirmImportModalContent.propTypes = {
  replacedRecordings: PropTypes.arrayOf(PropTypes.object).isRequired,
  onConfirmImportPress: PropTypes.func.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default ConfirmImportModalContent;

import PropTypes from 'prop-types';
import React, { Component } from 'react';
import FormInputGroup from 'Components/Form/FormInputGroup';
import Button from 'Components/Link/Button';
import ModalBody from 'Components/Modal/ModalBody';
import ModalContent from 'Components/Modal/ModalContent';
import ModalFooter from 'Components/Modal/ModalFooter';
import ModalHeader from 'Components/Modal/ModalHeader';
import { inputTypes, kinds } from 'Helpers/Props';
import translate from 'Utilities/String/translate';
import RecordingDescription from './RecordingDescription';
import styles from './SelectRecordingModalContent.css';

function isSameText(a, b) {
  return (a ?? '').trim().toLowerCase() === (b ?? '').trim().toLowerCase();
}

// The narrator tells two recordings apart, unless the library already has one by the same narrator.
function getSuggestedName(narrator, existingRecordings) {
  if (!narrator || existingRecordings.some((x) => isSameText(x.narrator, narrator) || isSameText(x.name, narrator))) {
    return '';
  }

  return narrator.split(/[,;&]/).length > 3 ? translate('FullCast') : narrator;
}

class SelectRecordingModalContent extends Component {

  //
  // Lifecycle

  constructor(props, context) {
    super(props, context);

    const {
      narrator,
      recording,
      recordingMode,
      existingRecordings
    } = props;

    this.state = {
      name: recordingMode === 'keepBoth' ? recording : getSuggestedName(narrator, existingRecordings)
    };
  }

  //
  // Listeners

  onNameChange = ({ value }) => {
    this.setState({ name: value });
  };

  onKeepBothPress = () => {
    this.props.onKeepBoth(this.state.name.trim());
  };

  //
  // Render

  render() {
    const {
      bookTitle,
      narrator,
      duration,
      quality,
      size,
      existingRecordings,
      onReplace,
      onModalClose
    } = this.props;

    const { name } = this.state;

    // Either would put the new copy in the folder of a recording that is already there.
    const isTaken = existingRecordings.some((x) => x.name && isSameText(x.name, name));
    const isInTitle = !!name.trim() && bookTitle.toLowerCase().endsWith(`(${name.trim().toLowerCase()})`);

    const errors = isTaken || isInTitle ? [{ message: translate('RecordingNameTaken') }] : [];

    return (
      <ModalContent onModalClose={onModalClose}>
        <ModalHeader>
          {translate('YouAlreadyHaveBook', { title: bookTitle })}
        </ModalHeader>

        <ModalBody>
          <div className={styles.section}>
            <div className={styles.heading}>
              {translate('CopyYouAreImporting')}
            </div>

            <div className={styles.existing}>
              <RecordingDescription
                narrator={narrator}
                duration={duration}
                quality={quality}
                size={size}
              />
            </div>
          </div>

          <div className={styles.section}>
            <div className={styles.heading}>
              {translate('InYourLibrary')}
            </div>

            {
              existingRecordings.map((existing) => {
                return (
                  <div
                    key={existing.name ?? ''}
                    className={styles.existing}
                  >
                    <RecordingDescription
                      {...existing}
                      name={existing.name ?? (existingRecordings.length > 1 ? translate('MainRecording') : undefined)}
                    />

                    <Button
                      className={styles.replaceButton}
                      kind={kinds.DANGER}
                      onPress={() => onReplace(existing.name ?? '')}
                    >
                      {translate('ReplaceThisOne')}
                    </Button>
                  </div>
                );
              })
            }
          </div>

          <div>
            <div className={styles.heading}>
              {translate('KeepBoth')}
            </div>

            <div className={styles.keepBoth}>
              <div className={styles.nameInput}>
                <FormInputGroup
                  type={inputTypes.TEXT}
                  name="recording"
                  value={name}
                  placeholder={translate('RecordingNamePlaceholder')}
                  helpText={translate('KeepBothHelpText')}
                  errors={errors}
                  onChange={this.onNameChange}
                />
              </div>

              <Button
                className={styles.keepBothButton}
                kind={kinds.SUCCESS}
                isDisabled={!name.trim() || isTaken || isInTitle}
                onPress={this.onKeepBothPress}
              >
                {translate('KeepBoth')}
              </Button>
            </div>
          </div>
        </ModalBody>

        <ModalFooter>
          <Button onPress={onModalClose}>
            {translate('Cancel')}
          </Button>
        </ModalFooter>
      </ModalContent>
    );
  }
}

SelectRecordingModalContent.propTypes = {
  bookTitle: PropTypes.string.isRequired,
  narrator: PropTypes.string,
  duration: PropTypes.number,
  quality: PropTypes.object,
  size: PropTypes.number,
  recording: PropTypes.string,
  recordingMode: PropTypes.string,
  existingRecordings: PropTypes.arrayOf(PropTypes.object).isRequired,
  onReplace: PropTypes.func.isRequired,
  onKeepBoth: PropTypes.func.isRequired,
  onModalClose: PropTypes.func.isRequired
};

export default SelectRecordingModalContent;
